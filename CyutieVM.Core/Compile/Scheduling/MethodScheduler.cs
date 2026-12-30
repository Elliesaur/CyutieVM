using CyutieVM.Core.Generate.Lift;

namespace CyutieVM.Core.Compile.Scheduling;

/// <summary>Compiles the methods of one pass on several threads and takes in each result in program order.</summary>
internal sealed class MethodScheduler
{
    private const int StackBytes = 256 * 1024 * 1024;

    private const int WindowPerThread = 8;

    private readonly CompileForecast _forecast;
    private readonly int _threads;

    public MethodScheduler(int threads, CompileForecast forecast)
    {
        if (threads < 1)
            throw new ArgumentOutOfRangeException(nameof(threads), threads, "A pass compiles on one thread or more.");

        _threads = threads;
        _forecast = forecast;
    }

    public void Run<TResult>(
        IReadOnlyList<int> order,
        CompileNumberings numberings,
        Func<int, string> named,
        Func<int, MethodRun, TResult> compile,
        Func<int, MethodRun, TResult?, Exception?, bool> taken,
        IReadOnlyDictionary<int, (MethodRun Run, TResult Result)>? remembered = null,
        PassSources? sources = null)
    {
        remembered ??= new Dictionary<int, (MethodRun, TResult)>();
        if (_threads == 1 || order.Count <= 1)
        {
            InOrder(order, numberings, named, compile, taken, remembered, sources);

            return;
        }

        new Pipeline<TResult>(this, order, numberings, named, compile, taken, remembered, sources).Run();
    }

    private void InOrder<TResult>(
        IReadOnlyList<int> order,
        CompileNumberings numberings,
        Func<int, string> named,
        Func<int, MethodRun, TResult> compile,
        Func<int, MethodRun, TResult?, Exception?, bool> taken,
        IReadOnlyDictionary<int, (MethodRun Run, TResult Result)> remembered,
        PassSources? sources)
    {
        foreach (var method in order)
        {
            if (remembered.TryGetValue(method, out var earlier) && numberings.TryTake(earlier.Run.Numberings))
            {
                _forecast.Record(named(method), earlier.Run.Numberings.Requests());
                if (!taken(method, earlier.Run, earlier.Result, null)) return;

                continue;
            }

            var run = StartRun(numberings.Reading(), sources);
            var result = default(TResult);
            Exception? raised = null;
            try
            {
                result = compile(method, run);
            }
            catch (Exception exception)
            {
                raised = exception;
            }

            if (!numberings.TryTake(run.Numberings))
                throw new InvalidOperationException(
                    "A compile that reads the pass's own numberings made a request the recorded results contradict.");

            _forecast.Record(named(method), run.Numberings.Requests());
            if (!taken(method, run, result, raised)) return;
        }
    }

    private static MethodRun StartRun(CompileNumberings reading, PassSources? sources)
    {
        return new MethodRun(reading, new MeaningLiftTally(), sources is null ? null : new CompileReads(sources));
    }

    private enum Current
    {
        Waiting,
        Compiling,
        Compiled
    }

    private sealed class Slot<TResult>
    {
        public Current Current { get; set; }

        public int Forecast { get; set; }

        public bool Exact { get; set; }

        public bool FromMemory { get; set; }

        public MethodRun? Run { get; set; }

        public TResult? Result { get; set; }

        public Exception? Error { get; set; }
    }

    private sealed class Pipeline<TResult>
    {
        private readonly MethodRequests[] _asks;
        private readonly Func<int, MethodRun, TResult> _compile;
        private readonly object _gate = new();
        private readonly Func<int, string> _describe;
        private readonly CompileNumberings _numberings;
        private readonly IReadOnlyList<int> _order;
        private readonly MethodScheduler _owner;
        private readonly Slot<TResult>[] _slots;
        private readonly Func<int, MethodRun, TResult?, Exception?, bool> _accept;
        private readonly int _window;
        private readonly PassSources? _sources;
        private CompileNumberings _basis;
        private int _forecasts;
        private int _next;
        private (int Literals, int Calls, int Types, int Kinds)[] _sizes = [];
        private bool _isStopped;

        public Pipeline(
            MethodScheduler owner,
            IReadOnlyList<int> order,
            CompileNumberings numberings,
            Func<int, string> named,
            Func<int, MethodRun, TResult> compile,
            Func<int, MethodRun, TResult?, Exception?, bool> taken,
            IReadOnlyDictionary<int, (MethodRun Run, TResult Result)> remembered,
            PassSources? sources)
        {
            _owner = owner;
            _sources = sources;
            _order = order;
            _numberings = numberings;
            _describe = named;
            _compile = compile;
            _accept = taken;
            _window = owner._threads * WindowPerThread;
            _slots = [.. order.Select(method => SlotFromMemory(remembered, method))];
            _asks = [.. order.Select(method => owner._forecast.Of(named(method)))];
            _basis = numberings;
        }

        /// <summary>Compiles and takes in every method. All threads are joined even when it throws.</summary>
        public void Run()
        {
            lock (_gate)
            {
                Forecast();
            }

            var workers = new Thread[_owner._threads];
            for (var worker = 0; worker < workers.Length; worker++)
            {
                workers[worker] = new Thread(Work, StackBytes) { IsBackground = true };
                workers[worker].Start();
            }

            try
            {
                Take();
            }
            finally
            {
                lock (_gate)
                {
                    _isStopped = true;
                    Monitor.PulseAll(_gate);
                }

                foreach (var worker in workers) worker.Join();
            }
        }

        private void Take()
        {
            lock (_gate)
            {
                while (_next < _order.Count)
                {
                    var slot = _slots[_next];
                    if (slot.Current != Current.Compiled)
                    {
                        Monitor.Wait(_gate);

                        continue;
                    }

                    if (!_numberings.TryTake(slot.Run!.Numberings))
                    {
                        if (slot.Exact)
                            throw new InvalidOperationException(
                                "A compile that reads the pass's own numberings made a request "
                                + "the recorded results contradict.");

                        // If a stored compile no longer matches the numberings, they have moved. Every later stored
                        // compile is compiled again.
                        if (slot.FromMemory)
                            foreach (var later in _slots.Skip(_next))
                                later.FromMemory = false;

                        slot.Exact = true;
                        slot.Current = Current.Waiting;
                        Forecast();
                        Monitor.PulseAll(_gate);

                        continue;
                    }

                    var method = _order[_next];
                    _owner._forecast.Record(_describe(method), slot.Run.Numberings.Requests());
                    var foreseen = MatchesForecast(_next);
                    if (!_accept(method, slot.Run, slot.Result, slot.Error))
                    {
                        _isStopped = true;
                        Monitor.PulseAll(_gate);

                        return;
                    }

                    _slots[_next] = new Slot<TResult> { Current = Current.Compiled };
                    _next++;
                    if (!foreseen) Forecast();
                    Monitor.PulseAll(_gate);
                }
            }
        }

        private void Work()
        {
            while (true)
            {
                int at;
                int forecast;
                CompileNumberings reading;
                lock (_gate)
                {
                    while (true)
                    {
                        if (_isStopped || _next >= _order.Count) return;

                        at = Waiting();
                        if (at >= 0) break;

                        Monitor.Wait(_gate);
                    }

                    var slot = _slots[at];
                    slot.Current = Current.Compiling;
                    slot.Forecast = forecast = _forecasts;
                    reading = slot.Exact ? _numberings.Copy().Reading() : _basis.Reading();
                }

                var run = StartRun(reading, _sources);
                var result = default(TResult);
                Exception? raised = null;
                try
                {
                    result = _compile(_order[at], run);
                }
                catch (Exception exception)
                {
                    raised = exception;
                }

                lock (_gate)
                {
                    _asks[at] = run.Numberings.Requests();
                    var slot = _slots[at];
                    if (slot.Current == Current.Compiling && slot.Forecast == forecast)
                    {
                        slot.Current = Current.Compiled;
                        slot.Run = run;
                        slot.Result = result;
                        slot.Error = raised;
                    }

                    Monitor.PulseAll(_gate);
                }
            }
        }

        private int Waiting()
        {
            var end = Math.Min(_order.Count, _next + _window);
            for (var at = _next; at < end; at++)
                if (_slots[at].Current == Current.Waiting)
                    return at;

            return -1;
        }

        private void Forecast()
        {
            _forecasts++;
            _basis = _numberings.Copy();
            _sizes = new (int, int, int, int)[_order.Count];
            for (var at = _next; at < _order.Count; at++)
            {
                _basis.Forecast(_asks[at]);
                _sizes[at] = _basis.Sizes;

                var slot = _slots[at];
                if (slot.Current == Current.Waiting || slot.Exact || slot.FromMemory) continue;

                slot.Current = Current.Waiting;
                slot.Run = null;
                slot.Result = default;
                slot.Error = null;
            }
        }

        private static Slot<TResult> SlotFromMemory(
            IReadOnlyDictionary<int, (MethodRun Run, TResult Result)> remembered, int method)
        {
            return remembered.TryGetValue(method, out var earlier)
                ? new Slot<TResult>
                {
                    Current = Current.Compiled, FromMemory = true, Run = earlier.Run, Result = earlier.Result
                }
                : new Slot<TResult>();
        }

        private bool MatchesForecast(int at)
        {
            return _numberings.Sizes == _sizes[at] && _numberings.Begins(_basis);
        }
    }
}
