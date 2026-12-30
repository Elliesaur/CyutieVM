using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Crypto.Primitives;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Select.Sets;
using CyutieVM.Core.Vm;
using CyutieVM.Core.Vm.TinyVm;

namespace CyutieVM.Core.Compile.Builder;

/// <summary>Generates the IL of a shape's fetch and dispatch loop.</summary>
internal static partial class ShapeBuilder
{
    private const ulong LayoutStream = 1UL << 32;

    private const ulong MeaningStream = 2UL << 32;

    private const int Halt = int.MinValue;

    private const int Zero = 9;

    private const int Entry = 10;

    private const int Floor = 11;

    private const int Ceiling = 12;

    private const int Region = 13;

    internal const int Table = 0;

    internal const int Chain = 1;

    /// <summary>Dispatch as a tree of tests over the index's bits.</summary>
    internal const int Tree = 2;

    /// <summary>Dispatch as one comparison and then a table of half the size.</summary>
    internal const int Halves = 3;

    /// <summary>Dispatch as a chain in a chosen order.</summary>
    internal const int Walk = 4;

    /// <summary>Dispatch as the lowest bit and then a table for each half.</summary>
    internal const int Fold = 5;

    internal const int Forms = 6;

    public static MethodDefinition Generate(
        ModuleDefinition module,
        TypeDefinition holder,
        string name,
        ulong seed,
        int variantIndex,
        byte returnAddress = 14,
        IMethodDescriptor? hostCall = null,
        SetDefinition? set = null,
        HeaderLayout? image = null,
        bool resolves = true,
        RegisterLayout? file = null,
        bool? driven = null)
    {
        var i32 = module.CorLibTypeFactory.Int32;
        var i64 = module.CorLibTypeFactory.Int64;
        var longs = i64.MakeSzArrayType();
        var ints = i32.MakeSzArrayType();

        // A body that reads from machine memory takes one start address because the arguments cannot hold seventeen
        // runs.
        TypeSignature[] parameters = image is null
            ?
            [
                longs, ints, ints, longs, longs, longs, longs, longs, longs,
                i32, i32, i32, i32, i32, module.CorLibTypeFactory.Object
            ]
            : [i64];

        var signature = MethodSignature.CreateStatic(
            image is null || driven == true ? i32 : i64, parameters);

        var method = new MethodDefinition(name,
            MethodAttributes.Public | MethodAttributes.Static, signature);
        holder.Methods.Add(method);

        var body = new CilMethodBody();
        method.CilMethodBody = body;
        body.InitializeLocals = true;
        var il = body.Instructions;

        var locals = new Locals(body, i32, i64, image is not null);
        new Emitter(il, locals, method, module, seed, variantIndex,
            Draw(seed, variantIndex), returnAddress, hostCall, set, image, resolves, file, driven).Write();

        il.CalculateOffsets();
        il.OptimizeMacros();

        return method;
    }

    public static MethodDefinition Drives(
        ModuleDefinition module,
        TypeDefinition holder,
        string name,
        ulong seed,
        int variantIndex,
        HeaderLayout image,
        IReadOnlyList<MethodDefinition> executors,
        byte returnAddress = 14,
        IMethodDescriptor? hostCall = null,
        SetDefinition? set = null,
        bool resolves = true,
        RegisterLayout? file = null)
    {
        if (executors.Count < 1)
            throw new ArgumentOutOfRangeException(
                nameof(executors), "At least one executor is required.");

        var i32 = module.CorLibTypeFactory.Int32;
        var i64 = module.CorLibTypeFactory.Int64;

        var method = new MethodDefinition(name,
            MethodAttributes.Public | MethodAttributes.Static,
            MethodSignature.CreateStatic(i64, [i64]));
        holder.Methods.Add(method);

        var body = new CilMethodBody();
        method.CilMethodBody = body;
        body.InitializeLocals = true;
        var il = body.Instructions;

        var locals = new Locals(body, i32, i64, true);
        new Emitter(il, locals, method, module, seed, variantIndex,
            Draw(seed, variantIndex), returnAddress, hostCall, set, image, resolves, file,
            driven: false, executors: executors).Drive();

        il.CalculateOffsets();
        il.OptimizeMacros();

        return method;
    }

    /// <summary>Generates the entry point that starts a built interpreter.</summary>
    public static MethodDefinition Enters(
        ModuleDefinition module, TypeDefinition holder, string name, MethodDefinition runs,
        MemoryMap memory)
    {
        var method = new MethodDefinition(name,
            MethodAttributes.Public | MethodAttributes.Static,
            MethodSignature.CreateStatic(module.CorLibTypeFactory.Int64));
        holder.Methods.Add(method);

        var body = new CilMethodBody();
        method.CilMethodBody = body;
        body.InitializeLocals = true;

        var peek = module.DefaultImporter.ImportMethod(
            typeof(Mem).GetMethod(nameof(Mem.Peek), [typeof(long)])!);

        body.Instructions.Add(CilOpCodes.Ldc_I8, (long)memory.ImageRootCell);
        body.Instructions.Add(CilOpCodes.Call, peek);
        body.Instructions.Add(CilOpCodes.Call, runs);
        body.Instructions.Add(CilOpCodes.Ret);
        body.Instructions.CalculateOffsets();
        body.Instructions.OptimizeMacros();

        return method;
    }

    internal static Style Draw(ulong seed, int variantIndex)
    {
        var random = new SeededRandom(seed, (uint)variantIndex);
        var twist = (random.Next(4) * 2) + 1;
        var shift = random.Next(8);
        var sourceFirst = random.NextBoolean();
        var form = random.Next(Forms);
        var unsigned = random.NextBoolean();
        var kinds = Order(random, 3);
        var noise = random.Next(3);

        // At least two ways are needed to keep any single block from decoding every instruction.
        var ways = random.NextBoolean() ? 2 : 4;

        return new Style(twist, shift, sourceFirst, form, kinds, unsigned, noise, ways, random.NextUInt64() | 1UL);
    }

    /// <summary>Chooses the order the handlers are emitted in.</summary>
    internal static int[] Layout(ulong seed, int count)
    {
        return Order(new SeededRandom(seed, LayoutStream), count);
    }

    /// <summary>Chooses which semantic each opcode of a shape runs.</summary>
    internal static int[] Meaning(ulong seed, int variant, int count)
    {
        return Order(new SeededRandom(seed, MeaningStream | (uint)variant), count);
    }

    internal static int Coprime(int twist, int count)
    {
        for (var candidate = twist; ; candidate++)
            if (Gcd(candidate, count) == 1)
                return candidate;
    }

    private static int Gcd(int a, int b)
    {
        while (b != 0) (a, b) = (b, a % b);

        return a;
    }

    private static int[] Order(SeededRandom random, int count)
    {
        var order = Enumerable.Range(0, count).ToArray();
        random.Shuffle<int>(order);

        return order;
    }

    /// <summary>Represents the parameters that vary a build's shape.</summary>
    internal readonly record struct Style(
        int Twist,
        int Shift,
        bool SourceFirst,
        int Form,
        int[] Kinds,
        bool Unsigned,
        int Noise,
        int Ways,
        ulong Split);

    private sealed class Locals
    {
        private const int BandCount = 9;

        internal Locals(
            CilMethodBody body, TypeSignature i32, TypeSignature i64, bool fromMemory = false)
        {
            Position = Add(body, i32);
            Word = Add(body, i64);
            Raw = Add(body, i32);
            Semantic = Add(body, i32);
            LeftKind = Add(body, i32);
            LeftRegister = Add(body, i32);
            Address = Add(body, i64);
            Left = Add(body, i64);
            Right = Add(body, i64);
            HasRight = Add(body, i32);
            RightRegister = Add(body, i32);
            Result = Add(body, i64);
            Scratch = Add(body, i64);
            Slot = Add(body, i32);
            Flags = Add(body, i64);
            Ordering = Add(body, i64);
            RightKind = Add(body, i32);
            Below = Add(body, i32);
            CellMask = Add(body, i64);
            Noise = Add(body, i64);
            RegisterValue = Add(body, i64);
            FlagsRegister = Add(body, i32);
            FlagsEncoded = Add(body, i64);
            if (!fromMemory) return;

            Image = Add(body, i64);
            Floor = Add(body, i32);
            Ceiling = Add(body, i32);
            Region = Add(body, i32);
            Status = Add(body, i32);
            Bounds = Add(body, i64);

            // The two memory runs share one band.
            var bands = new CilLocalVariable[BandCount];
            for (var n = 0; n < bands.Length; n++) bands[n] = n == 7 ? bands[6] : Add(body, i64);

            Bands = bands;
        }

        internal CilLocalVariable[] Bands { get; } = [];

        internal CilLocalVariable Image { get; } = null!;

        internal CilLocalVariable Floor { get; } = null!;

        internal CilLocalVariable Ceiling { get; } = null!;

        internal CilLocalVariable Region { get; } = null!;

        internal CilLocalVariable Status { get; } = null!;

        /// <summary>Gets the floor and ceiling of a region packed in one value.</summary>
        internal CilLocalVariable Bounds { get; } = null!;

        internal CilLocalVariable Position { get; }

        internal CilLocalVariable Word { get; }

        internal CilLocalVariable Raw { get; }

        internal CilLocalVariable Semantic { get; }

        internal CilLocalVariable LeftKind { get; }

        internal CilLocalVariable LeftRegister { get; }

        internal CilLocalVariable Address { get; }

        internal CilLocalVariable Left { get; }

        internal CilLocalVariable Right { get; }

        internal CilLocalVariable HasRight { get; }

        internal CilLocalVariable RightRegister { get; }

        internal CilLocalVariable Result { get; }

        internal CilLocalVariable Scratch { get; }

        internal CilLocalVariable Slot { get; }

        internal CilLocalVariable Flags { get; }

        /// <summary>Gets the signed ordering bit that a jump combines with the zero bit.</summary>
        internal CilLocalVariable Ordering { get; }

        internal CilLocalVariable RightKind { get; }

        internal CilLocalVariable Below { get; }

        internal CilLocalVariable CellMask { get; }

        internal CilLocalVariable Noise { get; }

        internal CilLocalVariable RegisterValue { get; }

        /// <summary>Gets the register that receives a comparison's flags in this region.</summary>
        internal CilLocalVariable FlagsRegister { get; }

        internal CilLocalVariable FlagsEncoded { get; }

        private static CilLocalVariable Add(CilMethodBody body, TypeSignature type)
        {
            return body.Declare(new CilLocalVariable(type));
        }
    }
}
