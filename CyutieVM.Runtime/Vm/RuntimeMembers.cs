using System.Reflection;

namespace CyutieVM.Core.Vm;

/// <summary>Finds a method by a hash of its name. Nothing in the assembly has to name it.</summary>
public static class RuntimeMembers
{
    private const BindingFlags Every =
        BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    /// <summary>Returns the address of a static method or zero if the type has none of that name.</summary>
    public static nint OfType(RuntimeTypeHandle type, ulong name, ulong takes)
    {
        return Find(Type.GetTypeFromHandle(type)!, name, takes);
    }

    /// <summary>Returns the address of an object's method or zero if the object has none of that name.</summary>
    public static nint OfObject(object target, ulong name, ulong takes)
    {
        return Find(target.GetType(), name, takes);
    }

    /// <summary>Returns a hash with a text in it.</summary>
    public static ulong Mix(ulong hash, string text)
    {
        foreach (var one in text) hash = Mix(hash, one);

        return hash;
    }

    /// <summary>Returns a hash with a value in it.</summary>
    public static ulong Mix(ulong hash, ulong value)
    {
        hash = unchecked((hash ^ value) * 0x9FB21C651E98DF25UL);

        return hash ^ (hash >> 31);
    }

    private static nint Find(Type type, ulong name, ulong takes)
    {
        foreach (var method in type.GetMethods(Every))
        {
            if (Mix(0, method.Name) != name || method.IsGenericMethodDefinition) continue;

            var hash = 0UL;
            foreach (var parameter in method.GetParameters()) hash = Mix(hash, parameter.ParameterType.Name);
            if (hash == takes) return method.MethodHandle.GetFunctionPointer();
        }

        return 0;
    }
}
