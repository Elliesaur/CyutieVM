using System.Reflection;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>Lists every way an engine gets an address inside its image.</summary>
internal static class PointerRoutes
{
    public static IReadOnlyList<PointerRoute> All { get; } =
    [
        new PointerRoute
        {
            InMetadata = false,
            Choose = (site, targets) => targets.AddData(site),
            Locate = LocateData,
            Bytes = (_, site) => site.Data!
        },
        new PointerRoute
        {
            InMetadata = false,
            Choose = (site, targets) => targets.AddData(site),
            Locate = LocateStatic,
            Bytes = (_, site) => site.Data!
        },
        new PointerRoute
        {
            Choose = (site, targets) => site.Member = targets.Type(),
            Locate = LocateTypeName,
            Bytes = (parts, site) => parts.Name(Type(parts, site).Name)
        },
        new PointerRoute
        {
            Choose = (site, targets) => site.Member = targets.Method(),
            Locate = code => LocateMemberName(code, "RuntimeMethodHandle"),
            Bytes = (parts, site) => parts.Name(Method(parts, site).Name)
        },
        new PointerRoute
        {
            Choose = (site, targets) => site.Member = targets.Field(),
            Locate = code => LocateMemberName(code, "RuntimeFieldHandle"),
            Bytes = (parts, site) => parts.Name(Field(parts, site).Name)
        },
        new PointerRoute
        {
            Choose = (site, targets) => site.Member = targets.Method(),
            Locate = code => LocateText(code, "GetName"),
            Bytes = (parts, site) => parts.Name(Method(parts, site).Name)
        },
        new PointerRoute
        {
            Choose = (site, targets) => site.Member = targets.Outermost(),
            Locate = code => LocateText(code, "GetNamespace"),
            Bytes = (parts, site) => parts.Name(Type(parts, site).Namespace)
        },
        new PointerRoute
        {
            Choose = (site, targets) => site.Text = targets.Text(),
            Locate = LocateUserString,
            Bytes = (parts, site) => parts.UserString(site.Text!),
            Argument = (parts, site) => parts.UserStringToken(site.Text!)
        },
        new PointerRoute
        {
            Choose = (site, targets) => site.Member = targets.Method(),
            Locate = code => LocateSignature(code, "GetSigOfMethodDef", PushToken),
            Bytes = (parts, site) => parts.Blob(Method(parts, site).Signature)
        },
        new PointerRoute
        {
            Choose = (site, targets) => site.Member = targets.Field(),
            Locate = code => LocateSignature(code, "GetSigOfFieldDef", PushToken),
            Bytes = (parts, site) => parts.Blob(Field(parts, site).Signature)
        },
        new PointerRoute
        {
            Choose = (site, targets) => site.Member = targets.Method(),
            Locate = code => LocateSignature(code, "GetSignatureFromToken", PushToken),
            Bytes = (parts, site) => parts.Blob(Method(parts, site).Signature)
        },
        new PointerRoute
        {
            Choose = (site, targets) => site.Row = targets.Draw.Next(int.MaxValue),
            Locate = code => LocateSignature(code, "GetMemberRefProps", PushArgument),
            Bytes = (parts, site) => parts.Blob(parts.Reference(site.Row).Row.Signature),
            Argument = (parts, site) => parts.Reference(site.Row).Token
        },
        new PointerRoute
        {
            Choose = (site, targets) => site.Row = targets.Draw.Next(int.MaxValue),
            Locate = LocateAttribute,
            Bytes = (parts, site) => parts.Blob(parts.Attribute(site.Row).Row.Value),
            Argument = (parts, site) => parts.Attribute(site.Row).Token
        },
        new PointerRoute
        {
            Choose = (site, targets) => targets.AddLiteral(site),
            Locate = LocateDefault,
            Bytes = (parts, site) => parts.Blob(parts.Constant(site.Member!).Value),
            Argument = (parts, site) => parts.Token(site.Member!).ToInt32()
        },
        new PointerRoute
        {
            Choose = (site, targets) => targets.AddImport(site),
            Locate = LocateImport,
            Bytes = (parts, site) => parts.Name(parts.Import(site.Member!).ImportName)
        },
        new PointerRoute
        {
            Choose = (site, targets) => targets.AddProperty(site),
            Locate = LocateProperty,
            Bytes = (parts, site) => parts.Name(
                parts.Tables.GetTable<PropertyDefinitionRow>()[(int)parts.Token(site.Member!).Rid - 1].Name),
            Argument = (parts, site) => parts.Token(site.Member!).ToInt32()
        },
        new PointerRoute
        {
            Choose = (site, targets) => targets.AddEvent(site),
            Locate = LocateEvent,
            Bytes = (parts, site) => parts.Name(
                parts.Tables.GetTable<EventDefinitionRow>()[(int)parts.Token(site.Member!).Rid - 1].Name),
            Argument = (parts, site) => parts.Token(site.Member!).ToInt32()
        }
    ];

    private static TypeDefinitionRow Type(ImageParts parts, PointerSite site)
    {
        return parts.Tables.GetTable<TypeDefinitionRow>()[(int)parts.Token(site.Member!).Rid - 1];
    }

    private static MethodDefinitionRow Method(ImageParts parts, PointerSite site)
    {
        return parts.Tables.GetTable<MethodDefinitionRow>()[(int)parts.Token(site.Member!).Rid - 1];
    }

    private static FieldDefinitionRow Field(ImageParts parts, PointerSite site)
    {
        return parts.Tables.GetTable<FieldDefinitionRow>()[(int)parts.Token(site.Member!).Rid - 1];
    }

    private static void LocateData(PointerCode code)
    {
        var pointer = code.Local(code.Types.Void.MakePointerType());
        var size = code.Local(code.Types.UInt32);
        var taken = code.Internal(code.Site.Member!);
        code.Add(CilOpCodes.Ldloca, pointer);
        code.Add(CilOpCodes.Ldloca, size);
        code.Call(
            code.Core("System", "RuntimeFieldHandle"), "GetRVAFieldInfo", code.Types.Boolean, taken,
            code.Types.Void.MakePointerType().MakeByReferenceType(), code.Types.UInt32.MakeByReferenceType());
        code.Add(CilOpCodes.Pop);
        code.TakeFrom(pointer);
        code.Add(CilOpCodes.Ldloc, size);
        code.Add(CilOpCodes.Conv_U8);
        code.Add(CilOpCodes.Stloc, code.Left);
    }

    private static void LocateStatic(PointerCode code)
    {
        var info = code.Core("System.Reflection", "RtFieldInfo");
        code.Member(code.Site.Member!);
        code.Add(CilOpCodes.Castclass, info);
        code.Call(
            code.Core("System", "RuntimeFieldHandle"), "GetStaticFieldAddress", code.Types.IntPtr,
            info.ToTypeSignature(false));
        code.Take();
        code.Add(CilOpCodes.Ldc_I8, (long)code.Site.Data!.Length);
        code.Add(CilOpCodes.Stloc, code.Left);
    }

    private static void LocateTypeName(PointerCode code)
    {
        var owner = code.Core("System", "RuntimeTypeHandle");
        var table = code.Core("System.Runtime.CompilerServices", "MethodTable").ToTypeSignature(true);
        code.Value(code.Site.Member!);
        code.Call(
            owner, "GetUtf8NameInternal", code.Types.Void.MakePointerType(), table.MakePointerType());
        code.Take();
    }

    private static void LocateMemberName(PointerCode code, string owner)
    {
        var taken = code.Internal(code.Site.Member!);
        code.Call(code.Core("System", owner), "GetUtf8NameInternal", code.Types.Void.MakePointerType(), taken);
        code.Take();
    }

    // Pushes the object that the importer calls work on.
    private static void PushScope(PointerCode code)
    {
        var module = code.Core("System.Reflection", "RuntimeModule");
        code.Member(code.Site.Record.DeclaringType!);
        code.Add(CilOpCodes.Callvirt, code.Public(typeof(Type).GetProperty(nameof(System.Type.Module))!.GetMethod!));
        code.Add(CilOpCodes.Castclass, module);
        code.Call(
            code.Core("System.Reflection", "MetadataImport"), "GetMetadataImport", code.Types.IntPtr,
            module.ToTypeSignature(false));
    }

    private static void PushToken(PointerCode code)
    {
        code.Member(code.Site.Member!);
        code.Add(
            CilOpCodes.Callvirt,
            code.Public(typeof(MemberInfo).GetProperty(nameof(MemberInfo.MetadataToken))!.GetMethod!));
    }

    private static void PushArgument(PointerCode code)
    {
        code.Add(CilOpCodes.Ldsfld, code.Site.Argument);
        code.Add(CilOpCodes.Conv_I4);
    }

    // The scope and token must be on the stack below the addresses of the results.
    private static void Import(PointerCode code, string name, params TypeSignature[] results)
    {
        TypeSignature[] takes =
        [
            code.Types.IntPtr, code.Types.Int32, .. results.Select(result => result.MakeByReferenceType())
        ];
        code.Call(code.Core("System.Reflection", "MetadataImport"), name, code.Types.Int32, takes);
        code.Add(CilOpCodes.Pop);
    }

    private static CilLocalVariable Result(PointerCode code, TypeSignature type)
    {
        var local = code.Local(type);
        code.Add(CilOpCodes.Ldloca, local);

        return local;
    }

    // The importer returns a blob as a constant array.
    private static void TakeArray(PointerCode code, CilLocalVariable array)
    {
        code.Add(CilOpCodes.Ldloca, array);
        code.Field(code.Core("System.Reflection", "ConstArray"), "m_constArray", code.Types.IntPtr);
        code.Take();
    }

    private static TypeSignature Array(PointerCode code)
    {
        return code.Core("System.Reflection", "ConstArray").ToTypeSignature(true);
    }

    private static void LocateText(PointerCode code, string name)
    {
        var pointer = code.Types.Byte.MakePointerType();
        PushScope(code);
        PushToken(code);
        var text = Result(code, pointer);
        Import(code, name, pointer);
        code.TakeFrom(text);
    }

    private static void LocateUserString(PointerCode code)
    {
        // The load puts the text in the heap of the image.
        code.Add(CilOpCodes.Ldstr, code.Site.Text);
        code.Add(CilOpCodes.Pop);

        var pointer = code.Types.Char.MakePointerType();
        PushScope(code);
        PushArgument(code);
        var text = Result(code, pointer);
        Result(code, code.Types.Int32);
        Import(code, "GetUserString", pointer, code.Types.Int32);
        code.TakeFrom(text);
    }

    private static void LocateSignature(PointerCode code, string name, Action<PointerCode> token)
    {
        PushScope(code);
        token(code);
        var array = Result(code, Array(code));
        Import(code, name, Array(code));
        TakeArray(code, array);
    }

    private static void LocateAttribute(PointerCode code)
    {
        PushScope(code);
        PushArgument(code);
        Result(code, code.Types.Int32);
        var array = Result(code, Array(code));
        Import(code, "GetCustomAttributeProps", code.Types.Int32, Array(code));
        TakeArray(code, array);
    }

    private static void LocateDefault(PointerCode code)
    {
        var pointer = code.Types.Char.MakePointerType();
        PushScope(code);
        PushArgument(code);
        Result(code, code.Types.Int64);
        var text = Result(code, pointer);
        Result(code, code.Types.Int32);
        Result(code, code.Types.Int32);
        Import(code, "GetDefaultValue", code.Types.Int64, pointer, code.Types.Int32, code.Types.Int32);
        code.TakeFrom(text);
    }

    private static void LocateImport(PointerCode code)
    {
        var pointer = code.Types.Byte.MakePointerType();
        PushScope(code);
        PushToken(code);
        Result(code, code.Types.Int32);
        var entry = Result(code, pointer);
        Result(code, pointer);
        Import(code, "GetPInvokeMap", code.Types.Int32, pointer, pointer);
        code.TakeFrom(entry);
    }

    private static void LocateProperty(PointerCode code)
    {
        var pointer = code.Types.Void.MakePointerType();
        PushScope(code);
        PushArgument(code);
        var name = Result(code, pointer);
        Result(code, code.Types.Int32);
        Result(code, Array(code));
        Import(code, "GetPropertyProps", pointer, code.Types.Int32, Array(code));
        code.TakeFrom(name);
    }

    private static void LocateEvent(PointerCode code)
    {
        var pointer = code.Types.Void.MakePointerType();
        PushScope(code);
        PushArgument(code);
        var name = Result(code, pointer);
        Result(code, code.Types.Int32);
        Import(code, "GetEventProps", pointer, code.Types.Int32);
        code.TakeFrom(name);
    }
}
