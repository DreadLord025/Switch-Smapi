using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;

namespace HarmonyLib;

/// <summary>General-purpose helpers used by Harmony and mods for formatting reflection objects.</summary>
public static class GeneralExtensions
{
    /// <summary>Joins an enumeration into a string using an optional value converter and delimiter.</summary>
    public static string Join<T>(this IEnumerable<T> enumeration, Func<T, string>? converter = null, string delimiter = ", ")
    {
        ArgumentNullException.ThrowIfNull(enumeration);
        converter ??= value => value?.ToString() ?? "null";
        StringBuilder builder = new StringBuilder();
        foreach (T item in enumeration)
        {
            if (builder.Length > 0)
                builder.Append(delimiter);
            builder.Append(converter(item));
        }
        return builder.ToString();
    }

    /// <summary>Converts an array of types (for example method parameters) into a human readable form including brackets.</summary>
    public static string Description(this Type[]? parameters)
    {
        if (parameters is null)
            return "()";
        return "(" + parameters.Join(type => type?.FullDescription() ?? "null", ", ") + ")";
    }

    /// <summary>Returns a full, human readable description of a type without assembly details.</summary>
    public static string FullDescription(this Type? type)
    {
        if (type is null)
            return "null";
        if (type.IsGenericParameter)
            return type.Name;
        if (type.IsByRef)
            return type.GetElementType()?.FullDescription() + "&";
        if (type.IsArray)
        {
            Type? element = type.GetElementType();
            return element is null ? type.Name : element.FullDescription() + "[" + new string(',', type.GetArrayRank() - 1) + "]";
        }
        if (type.IsGenericType)
        {
            string name = (type.GetGenericTypeDefinition().FullName ?? type.Name).Replace('+', '.');
            int tick = name.IndexOf('`');
            if (tick >= 0)
                name = name.Substring(0, tick);
            StringBuilder builder = new StringBuilder(name);
            builder.Append('<');
            Type[] arguments = type.GetGenericArguments();
            for (int i = 0; i < arguments.Length; i++)
            {
                if (i > 0)
                    builder.Append(", ");
                builder.Append(arguments[i].FullDescription());
            }
            builder.Append('>');
            return builder.ToString();
        }
        return (type.FullName ?? type.Name).Replace('+', '.');
    }

    /// <summary>Returns a full, human readable description of a method or constructor without assembly details.</summary>
    public static string FullDescription(this MethodBase? member)
    {
        if (member is null)
            return "null";
        Type returnType = member is MethodInfo info ? info.ReturnType : typeof(void);
        string generics = string.Empty;
        if (member.IsGenericMethodDefinition)
            generics = "<" + member.GetGenericArguments().Join(argument => argument.Name, ", ") + ">";
        string parameters = member.GetParameters().Join(parameter => parameter.ParameterType.FullDescription() + " " + parameter.Name, ", ");
        string declaringType = member.DeclaringType?.FullDescription() ?? string.Empty;
        return $"{returnType.FullDescription()} {declaringType}:{member.Name}{generics}({parameters})";
    }

    /// <summary>Converts parameter infos into an array of their parameter types.</summary>
    public static Type[] Types(this ParameterInfo[] pinfo)
    {
        ArgumentNullException.ThrowIfNull(pinfo);
        Type[] types = new Type[pinfo.Length];
        for (int i = 0; i < pinfo.Length; i++)
            types[i] = pinfo[i].ParameterType;
        return types;
    }

    /// <summary>Reads a value from a dictionary, returning the default value when the key is missing.</summary>
#pragma warning disable CS8714 // matches Harmony's unconstrained signature
    public static T GetValueSafe<S, T>(this Dictionary<S, T> dictionary, S key)
    {
        if (dictionary is not null && dictionary.TryGetValue(key, out T? value))
            return value;
        return default!;
    }
#pragma warning restore CS8714

    /// <summary>Reads a typed value from an object dictionary, returning the default value when missing or of another type.</summary>
    public static T GetTypedValue<T>(this Dictionary<string, object> dictionary, string key)
    {
        if (dictionary is not null && dictionary.TryGetValue(key, out object? value) && value is T typed)
            return typed;
        return default!;
    }

    /// <summary>Wraps a string in quote characters and escapes special characters as a C# literal.</summary>
    public static string ToLiteral(this string input, string quoteChar = "\"")
    {
        ArgumentNullException.ThrowIfNull(input);
        StringBuilder literal = new StringBuilder(input.Length + 2);
        literal.Append(quoteChar);
        foreach (char c in input)
        {
            switch (c)
            {
                case '\\': literal.Append("\\\\"); break;
                case '\0': literal.Append("\\0"); break;
                case '\a': literal.Append("\\a"); break;
                case '\b': literal.Append("\\b"); break;
                case '\f': literal.Append("\\f"); break;
                case '\n': literal.Append("\\n"); break;
                case '\r': literal.Append("\\r"); break;
                case '\t': literal.Append("\\t"); break;
                case '\v': literal.Append("\\v"); break;
                case '\'': literal.Append("\\'"); break;
                case '"': literal.Append("\\\""); break;
                default: literal.Append(c); break;
            }
        }
        literal.Append(quoteChar);
        return literal.ToString();
    }
}

/// <summary>Ready-made Harmony transpilers. They operate on instruction lists only; no IL is generated here.</summary>
public static class Transpilers
{
    /// <summary>Replaces all calls to one method with calls to another method with the same signature.</summary>
    public static IEnumerable<CodeInstruction> MethodReplacer(this IEnumerable<CodeInstruction> instructions, MethodBase from, MethodBase to)
    {
        ArgumentNullException.ThrowIfNull(instructions);
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        foreach (CodeInstruction instruction in instructions)
        {
            if (instruction.operand is MethodBase method && MethodMatches(method, from))
                instruction.operand = to;
            yield return instruction;
        }
    }

    /// <summary>Applies an action to every instruction that matches a predicate.</summary>
    public static IEnumerable<CodeInstruction> Manipulator(this IEnumerable<CodeInstruction> instructions, Func<CodeInstruction, bool> predicate, Action<CodeInstruction> action)
    {
        ArgumentNullException.ThrowIfNull(instructions);
        ArgumentNullException.ThrowIfNull(predicate);
        ArgumentNullException.ThrowIfNull(action);
        foreach (CodeInstruction instruction in instructions)
        {
            if (predicate(instruction))
                action(instruction);
            yield return instruction;
        }
    }

    /// <summary>Not available in the no-JIT build: logging from a transpiler requires emitting an IL call.</summary>
    /// <exception cref="NotSupportedException">Always thrown.</exception>
    public static IEnumerable<CodeInstruction> DebugLogger(this IEnumerable<CodeInstruction> instructions, string text)
        => throw new NotSupportedException("Harmony transpiler helpers are not available in the Switch no-JIT build.");

    private static bool MethodMatches(MethodBase method, MethodBase expected)
    {
        if (method == expected)
            return true;
        if (method is MethodInfo left && expected is MethodInfo right)
        {
            if (left.IsGenericMethod && left.GetGenericMethodDefinition() == right)
                return true;
            if (right.IsGenericMethod && right.GetGenericMethodDefinition() == left)
                return true;
        }
        try
        {
            return method.Module == expected.Module && method.MetadataToken == expected.MetadataToken;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }
}
