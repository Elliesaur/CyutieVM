using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Vm.TinyVm;

namespace CyutieVM.Core.Compile.Builder;

internal static partial class ShapeBuilder
{
    private sealed partial class Emitter
    {
        private readonly bool _driven;

        private readonly IReadOnlyList<MethodDefinition> _executors;

        private void ExitRegion()
        {
            if (!_driven)
            {
                Branch(CilOpCodes.Br, _regions);

                return;
            }

            if (_image is null)
            {
                Load(_v.Position);
                _il.Add(CilOpCodes.Ret);

                return;
            }

            ReturnStatus(Image.Exited);
        }

        private void HaltsAway()
        {
            ReturnStatus(Image.BadInstruction);
        }

        private void ReturnStatus(long status)
        {
            Poke(Image.Position, _v.Position);
            _il.Add(CilOpCodes.Ldc_I4, (int)status);
            _il.Add(CilOpCodes.Ret);
        }

        /// <summary>Emits a body that finds each region and dispatches it to one of several other bodies.</summary>
        internal void Drive()
        {
            Enter();

            _il.Add(_loop);

            // The fetch already wrote the region's bounds and index to the image.
            Poke(Image.Position, _v.Position);

            for (var at = 0; at < _executors.Count; at++)
            {
                var past = new CilInstruction(CilOpCodes.Nop);

                if (at < _executors.Count - 1)
                {
                    Load(_v.Region);
                    _il.Add(CilOpCodes.Ldc_I4, _executors.Count);
                    _il.Add(CilOpCodes.Rem);
                    _il.Add(CilOpCodes.Ldc_I4, at);
                    Branch(CilOpCodes.Bne_Un, past);
                }

                Load(_v.Image);
                _il.Add(CilOpCodes.Call, _executors[at]);
                Store(_v.Status);

                // Only this body writes the image's status cell.
                Peek(Image.Position);
                _il.Add(CilOpCodes.Conv_I4);
                Store(_v.Position);

                Load(_v.Status);
                Branch(CilOpCodes.Brfalse, _regions);
                Branch(CilOpCodes.Br, _finish);

                if (at < _executors.Count - 1) _il.Add(past);
            }

            Regions();
            Finish();
        }
    }
}
