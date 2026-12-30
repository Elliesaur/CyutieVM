using System.Reflection;
using System.Reflection.Metadata;
using System.Runtime.InteropServices;

namespace CyutieVM.Core.Vm;

/// <summary>
///     Asks the runtime for facts about the running module. A reader of one fact returns zero if the module no longer
///     has it.
/// </summary>
public static class RuntimeFacts
{
    private const BindingFlags Every = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public
                                       | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    /// <summary>Returns a hash with one more value in it.</summary>
    public static ulong Mix(ulong hash, ulong value)
    {
        hash = unchecked((hash ^ value) * 0xD6E8FEB86659FD93UL);

        return hash ^ (hash >> 29);
    }

    /// <summary>Returns a hash with a text and its length in it.</summary>
    public static ulong Mix(ulong hash, string text)
    {
        foreach (var one in text) hash = Mix(hash, one);

        return Mix(hash, (ulong)text.Length);
    }

    /// <summary>Mixes the signature bytes that the runtime returns for the tokens of rows into a hash.</summary>
    public static ulong Signatures(ulong hash, RuntimeTypeHandle type, long[] tokens)
    {
        var module = Type.GetTypeFromHandle(type)!.Module;
        foreach (var token in tokens)
        {
            if (token == 0) continue;

            try
            {
                foreach (var one in module.ResolveSignature((int)token)) hash = Mix(hash, one);
            }
            catch (Exception)
            {
                hash = ~hash;
            }
        }

        return hash;
    }

    /// <summary>Calls static methods with their own tokens and mixes the results into a hash.</summary>
    public static ulong Results(ulong hash, RuntimeTypeHandle type, long[] tokens)
    {
        var module = Type.GetTypeFromHandle(type)!.Module;
        foreach (var token in tokens)
        {
            if (token == 0) continue;

            try
            {
                hash = Mix(hash, unchecked((ulong)(long)module.ResolveMethod((int)token)!.Invoke(null, [token])!));
            }
            catch (Exception)
            {
                hash = ~hash;
            }
        }

        return hash;
    }

    /// <summary>Mixes bytes of the metadata or bytes before it in the same section into a hash.</summary>
    /// <param name="hash">The hash.</param>
    /// <param name="type">A type of the module.</param>
    /// <param name="places">
    ///     Each value has a run's distance from the metadata root above eight bits that contain its length.
    /// </param>
    public static unsafe ulong Bytes(ulong hash, RuntimeTypeHandle type, long[] places)
    {
        if (!Type.GetTypeFromHandle(type)!.Assembly.TryGetRawMetadata(out var metadata, out var length)) return ~hash;

        foreach (var place in places)
            for (var at = place >> 8; at < (place >> 8) + (place & 0xFF); at++)
                hash = Mix(hash, at < length ? metadata[at] : ulong.MaxValue);

        return hash;
    }

    /// <summary>Mixes the code of methods and the positions of their protected regions into a hash.</summary>
    public static ulong Code(ulong hash, RuntimeTypeHandle type, long[] tokens)
    {
        var module = Type.GetTypeFromHandle(type)!.Module;
        foreach (var token in tokens)
        {
            if (token == 0) continue;

            try
            {
                var body = module.ResolveMethod((int)token)!.GetMethodBody()!;
                var code = body.GetILAsByteArray()!;
                foreach (var one in code) hash = Mix(hash, one);
                foreach (var region in body.ExceptionHandlingClauses)
                    hash = Mix(
                        Mix(Mix(hash, (ulong)region.Flags), (ulong)region.TryOffset), (ulong)region.TryLength);
            }
            catch (Exception)
            {
                hash = ~hash;
            }
        }

        return hash;
    }

    /// <summary>Reads the data of a field by value.</summary>
    public static ulong Data(RuntimeFieldHandle field)
    {
        var hash = 0UL;
        var pinned = default(GCHandle);
        try
        {
            var value = FieldInfo.GetFieldFromHandle(field).GetValue(null)!;
            pinned = GCHandle.Alloc(value, GCHandleType.Pinned);
            for (var at = 0; at < Marshal.SizeOf(value); at += sizeof(long))
                hash = Mix(hash, unchecked((ulong)Marshal.ReadInt64(pinned.AddrOfPinnedObject(), at)));
        }
        catch (Exception)
        {
            hash = 0;
        }

        if (pinned.IsAllocated) pinned.Free();

        return hash;
    }

    /// <summary>Reads an array the runtime filled from the data of a field.</summary>
    public static ulong Array(long[] words)
    {
        var hash = 0UL;
        foreach (var word in words) hash = Mix(hash, unchecked((ulong)word));

        return hash;
    }

    /// <summary>Reads the stack limit, the local signature and the handlers of a method.</summary>
    public static ulong Body(RuntimeMethodHandle method)
    {
        try
        {
            var body = MethodBase.GetMethodFromHandle(method)!.GetMethodBody()!;

            return Mix(
                Mix((ulong)body.MaxStackSize, (ulong)body.LocalSignatureMetadataToken),
                (ulong)body.ExceptionHandlingClauses.Count);
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>Reads a string by its token.</summary>
    public static ulong String(RuntimeTypeHandle type, long token)
    {
        try
        {
            return Mix(0, Type.GetTypeFromHandle(type)!.Module.ResolveString((int)token));
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>Reads the name of the method that a token refers to.</summary>
    public static ulong Member(RuntimeTypeHandle type, long token)
    {
        try
        {
            return Mix(0, Type.GetTypeFromHandle(type)!.Module.ResolveMethod((int)token)!.Name);
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>Reads the identifier of the module.</summary>
    public static ulong Identifier(RuntimeTypeHandle type)
    {
        try
        {
            return Mix(0, Type.GetTypeFromHandle(type)!.Module.ModuleVersionId.ToString());
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>Reads the argument of the attribute on a type.</summary>
    public static ulong Attribute(RuntimeTypeHandle type)
    {
        try
        {
            var held = Type.GetTypeFromHandle(type)!.GetCustomAttributesData()[0];

            return unchecked((ulong)(long)held.ConstructorArguments[0].Value!);
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>Reads the default of a parameter.</summary>
    public static ulong Default(RuntimeMethodHandle method)
    {
        try
        {
            return unchecked((ulong)(long)MethodBase.GetMethodFromHandle(method)!.GetParameters()[0].RawDefaultValue!);
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>Reads the library and the entry point that an import specifies.</summary>
    public static ulong Import(RuntimeMethodHandle method)
    {
        try
        {
            var held = MethodBase.GetMethodFromHandle(method)!.GetCustomAttribute<DllImportAttribute>()!;

            return Mix(Mix(0, held.Value), held.EntryPoint!);
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>Reads the flags of a method.</summary>
    public static ulong Flags(RuntimeMethodHandle method)
    {
        try
        {
            var held = MethodBase.GetMethodFromHandle(method)!;

            return Mix((ulong)held.Attributes, (ulong)held.MethodImplementationFlags);
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>Reads the size of a struct and where its field lies.</summary>
    public static ulong Layout(RuntimeTypeHandle type)
    {
        try
        {
            var held = Type.GetTypeFromHandle(type)!;

            return Mix(
                (ulong)held.StructLayoutAttribute!.Size,
                (ulong)held.GetFields(Every)[0].GetCustomAttribute<FieldOffsetAttribute>()!.Value);
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>Reads the names of the fields of a type in the order they are declared.</summary>
    public static ulong Order(RuntimeTypeHandle type)
    {
        try
        {
            var hash = 0UL;
            foreach (var held in Type.GetTypeFromHandle(type)!.GetFields(Every)) hash = Mix(hash, held.Name);

            return hash;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>Reads the version of the assembly and of the runtime it was written for.</summary>
    public static ulong Version(RuntimeTypeHandle type)
    {
        try
        {
            var assembly = Type.GetTypeFromHandle(type)!.Module.Assembly;

            return Mix(Mix(0, assembly.GetName().Version!.ToString(4)), assembly.ImageRuntimeVersion);
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>Reads the names of the resources of the assembly.</summary>
    public static ulong Resources(RuntimeTypeHandle type)
    {
        try
        {
            var hash = 1UL;
            foreach (var name in Type.GetTypeFromHandle(type)!.Module.Assembly.GetManifestResourceNames())
                hash = Mix(hash, name);

            return hash;
        }
        catch (Exception)
        {
            return 0;
        }
    }
}
