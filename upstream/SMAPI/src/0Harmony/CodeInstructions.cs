using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using FlowControl = System.Reflection.\u0045mit.FlowControl;
using Label = System.Reflection.\u0045mit.Label;
using LocalBuilder = System.Reflection.\u0045mit.LocalBuilder;
using OpCode = System.Reflection.\u0045mit.OpCode;
using OpCodes = System.Reflection.\u0045mit.OpCodes;

namespace HarmonyLib;

/// <summary>The kind of an exception handling block attached to a <see cref="CodeInstruction"/>.</summary>
public enum ExceptionBlockType
{
    /// <summary>Marks the beginning of an exception block.</summary>
    BeginExceptionBlock,

    /// <summary>Marks the beginning of a catch handler.</summary>
    BeginCatchBlock,

    /// <summary>Marks the beginning of an exception filter handler.</summary>
    BeginExceptFilterBlock,

    /// <summary>Marks the beginning of a fault handler.</summary>
    BeginFaultBlock,

    /// <summary>Marks the beginning of a finally handler.</summary>
    BeginFinallyBlock,

    /// <summary>Marks the end of an exception block.</summary>
    EndExceptionBlock,
}

/// <summary>Describes an exception handling block in an IL instruction stream.</summary>
public class ExceptionBlock
{
    /// <summary>The kind of block.</summary>
    public ExceptionBlockType blockType;

    /// <summary>The caught exception type for catch blocks, or <c>null</c> otherwise.</summary>
    public Type? catchType;

    /// <summary>Creates a new exception block descriptor.</summary>
    public ExceptionBlock(ExceptionBlockType blockType, Type? catchType = null)
    {
        this.blockType = blockType;
        this.catchType = catchType;
    }
}

/// <summary>A single IL instruction with its operand, labels and exception blocks, used by Harmony transpilers.</summary>
/// <remarks>
/// This facade keeps the data model fully functional, but never generates or rewrites IL code: the offline
/// patcher applies transpilers at build time and the runtime facade rejects them.
/// </remarks>
public class CodeInstruction
{
    /// <summary>The IL opcode of the instruction.</summary>
    public OpCode opcode;

    /// <summary>The operand of the instruction (method, field, string, number, label, local, etc.), if any.</summary>
    public object? operand;

    /// <summary>Labels attached to the instruction.</summary>
    public List<Label> labels = new List<Label>();

    /// <summary>Exception blocks attached to the instruction.</summary>
    public List<ExceptionBlock> blocks = new List<ExceptionBlock>();

    /// <summary>Creates an empty instruction with the default opcode.</summary>
    internal CodeInstruction()
    {
    }

    /// <summary>Creates an instruction with the given opcode and optional operand.</summary>
    public CodeInstruction(OpCode opcode, object? operand = null)
    {
        this.opcode = opcode;
        this.operand = operand;
    }

    /// <summary>Creates a full copy (including labels and exception blocks) of another instruction.</summary>
    public CodeInstruction(CodeInstruction instruction)
    {
        ArgumentNullException.ThrowIfNull(instruction);
        opcode = instruction.opcode;
        operand = instruction.operand;
        labels = new List<Label>(instruction.labels);
        blocks = new List<ExceptionBlock>(instruction.blocks);
    }

    /// <summary>Clones the instruction and resets its labels and exception blocks.</summary>
    public CodeInstruction Clone() => new CodeInstruction(this) { labels = new List<Label>(), blocks = new List<ExceptionBlock>() };

    /// <summary>Clones the instruction and replaces its opcode.</summary>
    public CodeInstruction Clone(OpCode opcode)
    {
        CodeInstruction clone = Clone();
        clone.opcode = opcode;
        return clone;
    }

    /// <summary>Clones the instruction and replaces its operand.</summary>
    public CodeInstruction Clone(object? operand)
    {
        CodeInstruction clone = Clone();
        clone.operand = operand;
        return clone;
    }

    /// <summary>Creates an instruction that calls a method found on a type.</summary>
    public static CodeInstruction Call(Type type, string name, Type[]? parameters = null, Type[]? generics = null)
    {
        ArgumentNullException.ThrowIfNull(type);
        MethodInfo? method = AccessTools.Method(type, name, parameters, generics)
            ?? throw new ArgumentException($"No method found for type={type}, name={name}", nameof(name));
        return new CodeInstruction(OpCodes.Call, method);
    }

    /// <summary>Creates an instruction that calls a method given as a <c>TypeFullName:MethodName</c> string.</summary>
    public static CodeInstruction Call(string typeColonMethodname, Type[]? parameters = null, Type[]? generics = null)
    {
        MethodInfo? method = AccessTools.Method(typeColonMethodname, parameters, generics)
            ?? throw new ArgumentException($"No method found for {typeColonMethodname}", nameof(typeColonMethodname));
        return new CodeInstruction(OpCodes.Call, method);
    }

    /// <summary>Not available in the no-JIT build: creating a call instruction from a delegate closure requires IL code generation.</summary>
    /// <exception cref="NotSupportedException">Always thrown.</exception>
    public static CodeInstruction CallClosure<T>(T closure) where T : Delegate
        => throw new NotSupportedException("Harmony transpiler helpers are not available in the Switch no-JIT build.");

    /// <summary>Creates an instruction that loads a field.</summary>
    public static CodeInstruction LoadField(Type type, string name, bool useAddress = false)
    {
        FieldInfo field = AccessTools.Field(type, name)
            ?? throw new ArgumentException($"No field found for type={type}, name={name}", nameof(name));
        return new CodeInstruction(useAddress ? OpCodes.Ldflda : OpCodes.Ldfld, field);
    }

    /// <summary>Creates an instruction that stores a field.</summary>
    public static CodeInstruction StoreField(Type type, string name)
    {
        FieldInfo field = AccessTools.Field(type, name)
            ?? throw new ArgumentException($"No field found for type={type}, name={name}", nameof(name));
        return new CodeInstruction(OpCodes.Stfld, field);
    }

    /// <summary>Creates an instruction that loads a local variable using the shortest opcode form.</summary>
    public static CodeInstruction LoadLocal(int index, bool useAddress = false)
    {
        if (index < 0)
            throw new ArgumentOutOfRangeException(nameof(index));
        if (useAddress)
        {
            if (index <= byte.MaxValue)
                return new CodeInstruction(OpCodes.Ldloca_S, (byte)index);
            return new CodeInstruction(OpCodes.Ldloca, (short)index);
        }
        switch (index)
        {
            case 0: return new CodeInstruction(OpCodes.Ldloc_0);
            case 1: return new CodeInstruction(OpCodes.Ldloc_1);
            case 2: return new CodeInstruction(OpCodes.Ldloc_2);
            case 3: return new CodeInstruction(OpCodes.Ldloc_3);
        }
        if (index <= byte.MaxValue)
            return new CodeInstruction(OpCodes.Ldloc_S, (byte)index);
        return new CodeInstruction(OpCodes.Ldloc, (short)index);
    }

    /// <summary>Creates an instruction that stores a local variable using the shortest opcode form.</summary>
    public static CodeInstruction StoreLocal(int index)
    {
        if (index < 0)
            throw new ArgumentOutOfRangeException(nameof(index));
        switch (index)
        {
            case 0: return new CodeInstruction(OpCodes.Stloc_0);
            case 1: return new CodeInstruction(OpCodes.Stloc_1);
            case 2: return new CodeInstruction(OpCodes.Stloc_2);
            case 3: return new CodeInstruction(OpCodes.Stloc_3);
        }
        if (index <= byte.MaxValue)
            return new CodeInstruction(OpCodes.Stloc_S, (byte)index);
        return new CodeInstruction(OpCodes.Stloc, (short)index);
    }

    /// <summary>Creates an instruction that loads an argument using the shortest opcode form.</summary>
    public static CodeInstruction LoadArgument(int index, bool useAddress = false)
    {
        if (index < 0)
            throw new ArgumentOutOfRangeException(nameof(index));
        if (useAddress)
        {
            if (index <= byte.MaxValue)
                return new CodeInstruction(OpCodes.Ldarga_S, (byte)index);
            return new CodeInstruction(OpCodes.Ldarga, (short)index);
        }
        switch (index)
        {
            case 0: return new CodeInstruction(OpCodes.Ldarg_0);
            case 1: return new CodeInstruction(OpCodes.Ldarg_1);
            case 2: return new CodeInstruction(OpCodes.Ldarg_2);
            case 3: return new CodeInstruction(OpCodes.Ldarg_3);
        }
        if (index <= byte.MaxValue)
            return new CodeInstruction(OpCodes.Ldarg_S, (byte)index);
        return new CodeInstruction(OpCodes.Ldarg, (short)index);
    }

    /// <summary>Creates an instruction that stores an argument using the shortest opcode form.</summary>
    public static CodeInstruction StoreArgument(int index)
    {
        if (index < 0)
            throw new ArgumentOutOfRangeException(nameof(index));
        if (index <= byte.MaxValue)
            return new CodeInstruction(OpCodes.Starg_S, (byte)index);
        return new CodeInstruction(OpCodes.Starg, (short)index);
    }

    /// <summary>Returns a readable representation of the instruction.</summary>
    public override string ToString()
    {
        StringBuilder builder = new StringBuilder();
        foreach (Label label in labels)
        {
            builder.Append(label.ToString());
            builder.Append(": ");
        }
        builder.Append(opcode.Name);
        if (operand is not null)
        {
            builder.Append(' ');
            builder.Append(operand is string text ? "\"" + text + "\"" : operand.ToString());
        }
        return builder.ToString();
    }
}

/// <summary>Extension methods for inspecting <see cref="CodeInstruction"/> values.</summary>
public static class CodeInstructionExtensions
{
    /// <summary>Tests whether an opcode is a valid IL opcode.</summary>
    public static bool IsValid(this OpCode code) => code.Size > 0;

    /// <summary>Tests whether the instruction operand has an equal value (handling member, type, label, local and numeric operands).</summary>
    public static bool OperandIs(this CodeInstruction code, object value)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(value);

        object? operand = code.operand;
        if (operand is null)
            return false;
        if (operand is MemberInfo member && value is MemberInfo otherMember)
            return MemberEquals(member, otherMember);
        if (operand is Type type && value is Type otherType)
            return type == otherType;
        if (operand is Label label && value is Label otherLabel)
            return label == otherLabel;
        if (operand is LocalBuilder local && value is LocalBuilder otherLocal)
            return local.LocalIndex == otherLocal.LocalIndex;
        if (operand.GetType() == value.GetType())
            return operand.Equals(value);
        if (IsNumeric(operand) && IsNumeric(value))
            return Convert.ToDouble(operand, CultureInfo.InvariantCulture) == Convert.ToDouble(value, CultureInfo.InvariantCulture);
        return false;
    }

    /// <summary>Tests whether the instruction operand equals a member (method, field, constructor, property or type).</summary>
    public static bool OperandIs(this CodeInstruction code, MemberInfo value)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(value);
        return code.operand is MemberInfo member && MemberEquals(member, value);
    }

    /// <summary>Tests whether the instruction has the given opcode and an equal operands value.</summary>
    public static bool Is(this CodeInstruction code, OpCode opcode, object operand)
    {
        ArgumentNullException.ThrowIfNull(code);
        if (code.opcode != opcode)
            return false;
        if (operand is null)
            return true;
        return code.OperandIs(operand);
    }

    /// <summary>Tests whether the instruction has the given opcode and an equal member operand.</summary>
    public static bool Is(this CodeInstruction code, OpCode opcode, MemberInfo operand)
    {
        ArgumentNullException.ThrowIfNull(code);
        if (code.opcode != opcode)
            return false;
        if (operand is null)
            return true;
        return code.OperandIs(operand);
    }

    /// <summary>Tests whether the instruction loads an argument (in any <c>ldarg*</c> form), optionally with a specific index.</summary>
    public static bool IsLdarg(this CodeInstruction code, int? n = null)
    {
        ArgumentNullException.ThrowIfNull(code);
        if (code.opcode == OpCodes.Ldarg_0)
            return n is null || n.Value == 0;
        if (code.opcode == OpCodes.Ldarg_1)
            return n is null || n.Value == 1;
        if (code.opcode == OpCodes.Ldarg_2)
            return n is null || n.Value == 2;
        if (code.opcode == OpCodes.Ldarg_3)
            return n is null || n.Value == 3;
        if (code.opcode == OpCodes.Ldarg_S || code.opcode == OpCodes.Ldarg)
            return n is null || (TryGetInt(code.operand, out int index) && index == n.Value);
        return false;
    }

    /// <summary>Tests whether the instruction loads the address of an argument (<c>ldarga</c>), optionally with a specific index.</summary>
    public static bool IsLdarga(this CodeInstruction code, int? n = null)
    {
        ArgumentNullException.ThrowIfNull(code);
        if (code.opcode != OpCodes.Ldarga_S && code.opcode != OpCodes.Ldarga)
            return false;
        return n is null || (TryGetInt(code.operand, out int index) && index == n.Value);
    }

    /// <summary>Tests whether the instruction stores an argument (<c>starg</c>), optionally with a specific index.</summary>
    public static bool IsStarg(this CodeInstruction code, int? n = null)
    {
        ArgumentNullException.ThrowIfNull(code);
        if (code.opcode != OpCodes.Starg_S && code.opcode != OpCodes.Starg)
            return false;
        return n is null || (TryGetInt(code.operand, out int index) && index == n.Value);
    }

    /// <summary>Tests whether the instruction loads a local variable (in any <c>ldloc*</c> form), optionally a specific variable.</summary>
    public static bool IsLdloc(this CodeInstruction code, LocalBuilder? variable = null)
    {
        ArgumentNullException.ThrowIfNull(code);
        if (code.opcode == OpCodes.Ldloc_0)
            return variable is null || variable.LocalIndex == 0;
        if (code.opcode == OpCodes.Ldloc_1)
            return variable is null || variable.LocalIndex == 1;
        if (code.opcode == OpCodes.Ldloc_2)
            return variable is null || variable.LocalIndex == 2;
        if (code.opcode == OpCodes.Ldloc_3)
            return variable is null || variable.LocalIndex == 3;
        if (code.opcode == OpCodes.Ldloc_S || code.opcode == OpCodes.Ldloc)
        {
            if (variable is null)
                return true;
            if (code.operand is LocalBuilder local)
                return local.LocalIndex == variable.LocalIndex;
            return TryGetInt(code.operand, out int index) && index == variable.LocalIndex;
        }
        return false;
    }

    /// <summary>Tests whether the instruction stores a local variable (in any <c>stloc*</c> form), optionally a specific variable.</summary>
    public static bool IsStloc(this CodeInstruction code, LocalBuilder? variable = null)
    {
        ArgumentNullException.ThrowIfNull(code);
        if (code.opcode == OpCodes.Stloc_0)
            return variable is null || variable.LocalIndex == 0;
        if (code.opcode == OpCodes.Stloc_1)
            return variable is null || variable.LocalIndex == 1;
        if (code.opcode == OpCodes.Stloc_2)
            return variable is null || variable.LocalIndex == 2;
        if (code.opcode == OpCodes.Stloc_3)
            return variable is null || variable.LocalIndex == 3;
        if (code.opcode == OpCodes.Stloc_S || code.opcode == OpCodes.Stloc)
        {
            if (variable is null)
                return true;
            if (code.operand is LocalBuilder local)
                return local.LocalIndex == variable.LocalIndex;
            return TryGetInt(code.operand, out int index) && index == variable.LocalIndex;
        }
        return false;
    }

    /// <summary>Tests whether the instruction is a branch and returns its target label.</summary>
    public static bool Branches(this CodeInstruction code, out Label? label)
    {
        ArgumentNullException.ThrowIfNull(code);
        if (code.operand is Label value && (code.opcode.FlowControl == FlowControl.Branch || code.opcode.FlowControl == FlowControl.Cond_Branch))
        {
            label = value;
            return true;
        }
        label = null;
        return false;
    }

    /// <summary>Tests whether the instruction calls the given method.</summary>
    public static bool Calls(this CodeInstruction code, MethodInfo method)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(method);
        if (code.opcode != OpCodes.Call && code.opcode != OpCodes.Callvirt)
            return false;
        return code.OperandIs(method);
    }

    /// <summary>Tests whether the instruction loads any constant value.</summary>
    public static bool LoadsConstant(this CodeInstruction code)
    {
        ArgumentNullException.ThrowIfNull(code);
        OpCode op = code.opcode;
        return op == OpCodes.Ldc_I4_M1 || op == OpCodes.Ldc_I4_0 || op == OpCodes.Ldc_I4_1 || op == OpCodes.Ldc_I4_2
            || op == OpCodes.Ldc_I4_3 || op == OpCodes.Ldc_I4_4 || op == OpCodes.Ldc_I4_5 || op == OpCodes.Ldc_I4_6
            || op == OpCodes.Ldc_I4_7 || op == OpCodes.Ldc_I4_8 || op == OpCodes.Ldc_I4_S || op == OpCodes.Ldc_I4
            || op == OpCodes.Ldc_I8 || op == OpCodes.Ldc_R4 || op == OpCodes.Ldc_R8 || op == OpCodes.Ldnull
            || op == OpCodes.Ldstr;
    }

    /// <summary>Tests whether the instruction loads the given integral constant.</summary>
    public static bool LoadsConstant(this CodeInstruction code, long number)
    {
        ArgumentNullException.ThrowIfNull(code);
        switch (code.opcode.Name)
        {
            case "ldc.i4.m1": return number == -1;
            case "ldc.i4.0": return number == 0;
            case "ldc.i4.1": return number == 1;
            case "ldc.i4.2": return number == 2;
            case "ldc.i4.3": return number == 3;
            case "ldc.i4.4": return number == 4;
            case "ldc.i4.5": return number == 5;
            case "ldc.i4.6": return number == 6;
            case "ldc.i4.7": return number == 7;
            case "ldc.i4.8": return number == 8;
        }
        if (code.opcode == OpCodes.Ldc_I4_S || code.opcode == OpCodes.Ldc_I4 || code.opcode == OpCodes.Ldc_I8)
            return code.operand is not null && TryGetLong(code.operand, out long value) && value == number;
        return false;
    }

    /// <summary>Tests whether the instruction loads the given floating point constant.</summary>
    public static bool LoadsConstant(this CodeInstruction code, double number)
    {
        ArgumentNullException.ThrowIfNull(code);
        if (code.opcode == OpCodes.Ldc_R4)
            return code.operand is not null && Convert.ToSingle(code.operand, CultureInfo.InvariantCulture) == (float)number;
        if (code.opcode == OpCodes.Ldc_R8)
            return code.operand is not null && Convert.ToDouble(code.operand, CultureInfo.InvariantCulture) == number;
        return false;
    }

    /// <summary>Tests whether the instruction loads the given enum constant.</summary>
    public static bool LoadsConstant(this CodeInstruction code, Enum e)
    {
        ArgumentNullException.ThrowIfNull(e);
        return code.LoadsConstant(Convert.ToInt64(e, CultureInfo.InvariantCulture));
    }

    /// <summary>Tests whether the instruction loads the given string constant.</summary>
    public static bool LoadsConstant(this CodeInstruction code, string str)
    {
        ArgumentNullException.ThrowIfNull(code);
        if (str is null)
            throw new ArgumentNullException(nameof(str));
        return code.opcode == OpCodes.Ldstr && code.operand is string text && text == str;
    }

    /// <summary>Tests whether the instruction loads the given field (or its address).</summary>
    public static bool LoadsField(this CodeInstruction code, FieldInfo field, bool byAddress = false)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(field);
        OpCode opcode = field.IsStatic
            ? (byAddress ? OpCodes.Ldsflda : OpCodes.Ldsfld)
            : (byAddress ? OpCodes.Ldflda : OpCodes.Ldfld);
        return code.opcode == opcode && code.OperandIs(field);
    }

    /// <summary>Tests whether the instruction stores the given field.</summary>
    public static bool StoresField(this CodeInstruction code, FieldInfo field)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(field);
        OpCode opcode = field.IsStatic ? OpCodes.Stsfld : OpCodes.Stfld;
        return code.opcode == opcode && code.OperandIs(field);
    }

    /// <summary>Returns the local variable index targeted by a <c>ldloc</c>, <c>ldloca</c> or <c>stloc</c> instruction.</summary>
    public static int LocalIndex(this CodeInstruction code)
    {
        ArgumentNullException.ThrowIfNull(code);
        if (code.opcode == OpCodes.Ldloc_0 || code.opcode == OpCodes.Stloc_0)
            return 0;
        if (code.opcode == OpCodes.Ldloc_1 || code.opcode == OpCodes.Stloc_1)
            return 1;
        if (code.opcode == OpCodes.Ldloc_2 || code.opcode == OpCodes.Stloc_2)
            return 2;
        if (code.opcode == OpCodes.Ldloc_3 || code.opcode == OpCodes.Stloc_3)
            return 3;
        if (code.opcode == OpCodes.Ldloc_S || code.opcode == OpCodes.Ldloc || code.opcode == OpCodes.Stloc_S
            || code.opcode == OpCodes.Stloc || code.opcode == OpCodes.Ldloca_S || code.opcode == OpCodes.Ldloca)
        {
            if (code.operand is LocalBuilder local)
                return local.LocalIndex;
            if (TryGetInt(code.operand, out int index))
                return index;
        }
        throw new ArgumentException($"CodeInstruction is not a local variable instruction: {code}", nameof(code));
    }

    /// <summary>Returns the argument index targeted by a <c>ldarg</c>, <c>ldarga</c> or <c>starg</c> instruction.</summary>
    public static int ArgumentIndex(this CodeInstruction code)
    {
        ArgumentNullException.ThrowIfNull(code);
        if (code.opcode == OpCodes.Ldarg_0)
            return 0;
        if (code.opcode == OpCodes.Ldarg_1)
            return 1;
        if (code.opcode == OpCodes.Ldarg_2)
            return 2;
        if (code.opcode == OpCodes.Ldarg_3)
            return 3;
        if (code.opcode == OpCodes.Ldarg_S || code.opcode == OpCodes.Ldarg || code.opcode == OpCodes.Ldarga_S
            || code.opcode == OpCodes.Ldarga || code.opcode == OpCodes.Starg_S || code.opcode == OpCodes.Starg)
        {
            if (TryGetInt(code.operand, out int index))
                return index;
        }
        throw new ArgumentException($"CodeInstruction is not an argument instruction: {code}", nameof(code));
    }

    /// <summary>Adds labels to the instruction and returns it.</summary>
    public static CodeInstruction WithLabels(this CodeInstruction code, params Label[] labels)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(labels);
        code.labels.AddRange(labels);
        return code;
    }

    /// <summary>Adds labels to the instruction and returns it.</summary>
    public static CodeInstruction WithLabels(this CodeInstruction code, IEnumerable<Label> labels)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(labels);
        code.labels.AddRange(labels);
        return code;
    }

    /// <summary>Removes and returns all labels from the instruction.</summary>
    public static List<Label> ExtractLabels(this CodeInstruction code)
    {
        ArgumentNullException.ThrowIfNull(code);
        List<Label> labels = new List<Label>(code.labels);
        code.labels.Clear();
        return labels;
    }

    /// <summary>Moves all labels from this instruction to another instruction and returns this instruction.</summary>
    public static CodeInstruction MoveLabelsTo(this CodeInstruction code, CodeInstruction other)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(other);
        other.labels.AddRange(code.labels);
        code.labels.Clear();
        return code;
    }

    /// <summary>Moves all labels from another instruction to this instruction and returns this instruction.</summary>
    public static CodeInstruction MoveLabelsFrom(this CodeInstruction code, CodeInstruction other)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(other);
        other.MoveLabelsTo(code);
        return code;
    }

    /// <summary>Adds exception blocks to the instruction and returns it.</summary>
    public static CodeInstruction WithBlocks(this CodeInstruction code, params ExceptionBlock[] blocks)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(blocks);
        code.blocks.AddRange(blocks);
        return code;
    }

    /// <summary>Adds exception blocks to the instruction and returns it.</summary>
    public static CodeInstruction WithBlocks(this CodeInstruction code, IEnumerable<ExceptionBlock> blocks)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(blocks);
        code.blocks.AddRange(blocks);
        return code;
    }

    /// <summary>Removes and returns all exception blocks from the instruction.</summary>
    public static List<ExceptionBlock> ExtractBlocks(this CodeInstruction code)
    {
        ArgumentNullException.ThrowIfNull(code);
        List<ExceptionBlock> blocks = new List<ExceptionBlock>(code.blocks);
        code.blocks.Clear();
        return blocks;
    }

    /// <summary>Moves all exception blocks from this instruction to another instruction and returns this instruction.</summary>
    public static CodeInstruction MoveBlocksTo(this CodeInstruction code, CodeInstruction other)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(other);
        other.blocks.AddRange(code.blocks);
        code.blocks.Clear();
        return code;
    }

    /// <summary>Moves all exception blocks from another instruction to this instruction and returns this instruction.</summary>
    public static CodeInstruction MoveBlocksFrom(this CodeInstruction code, CodeInstruction other)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(other);
        other.MoveBlocksTo(code);
        return code;
    }

    internal static bool MemberEquals(MemberInfo member, MemberInfo other)
    {
        if (member == other)
            return true;
        if (member.GetType() == other.GetType() && member.Module == other.Module && member.MetadataToken == other.MetadataToken)
            return true;
        if (member is MethodInfo left && other is MethodInfo right)
        {
            if (left.IsGenericMethod && left.GetGenericMethodDefinition() == right)
                return true;
            if (right.IsGenericMethod && right.GetGenericMethodDefinition() == left)
                return true;
            if (left.DeclaringType == right.DeclaringType && left.Name == right.Name && left.ReturnType == right.ReturnType)
            {
                ParameterInfo[] leftParameters = left.GetParameters();
                ParameterInfo[] rightParameters = right.GetParameters();
                if (leftParameters.Length == rightParameters.Length)
                {
                    bool same = true;
                    for (int i = 0; i < leftParameters.Length; i++)
                    {
                        if (leftParameters[i].ParameterType != rightParameters[i].ParameterType)
                        {
                            same = false;
                            break;
                        }
                    }
                    if (same)
                        return true;
                }
            }
        }
        if (member is FieldInfo leftField && other is FieldInfo rightField)
            return leftField.DeclaringType == rightField.DeclaringType && leftField.Name == rightField.Name && leftField.FieldType == rightField.FieldType;
        return false;
    }

    internal static bool TryGetInt(object? operand, out int value)
    {
        switch (operand)
        {
            case byte b: value = b; return true;
            case sbyte sb: value = sb; return true;
            case short s: value = s; return true;
            case ushort us: value = us; return true;
            case int i: value = i; return true;
            case uint ui: value = unchecked((int)ui); return true;
            case long l: value = unchecked((int)l); return true;
            case LocalBuilder local: value = local.LocalIndex; return true;
            default: value = 0; return false;
        }
    }

    internal static bool TryGetLong(object? operand, out long value)
    {
        switch (operand)
        {
            case byte b: value = b; return true;
            case sbyte sb: value = sb; return true;
            case short s: value = s; return true;
            case ushort us: value = us; return true;
            case int i: value = i; return true;
            case uint ui: value = ui; return true;
            case long l: value = l; return true;
            case ulong ul: value = unchecked((long)ul); return true;
            default: value = 0; return false;
        }
    }

    private static bool IsNumeric(object value) => value is byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal;
}

/// <summary>Extension methods for matching sequences of <see cref="CodeInstruction"/> values.</summary>
public static class CodeInstructionsExtensions
{
    /// <summary>Tests whether the instructions start with the given sequence of matches.</summary>
    public static bool Matches(this IEnumerable<CodeInstruction> instructions, params CodeMatch[] matches)
    {
        ArgumentNullException.ThrowIfNull(instructions);
        ArgumentNullException.ThrowIfNull(matches);
        List<CodeInstruction> codes = new List<CodeInstruction>(instructions);
        int index = 0;
        foreach (CodeMatch match in matches)
        {
            if (index >= codes.Count)
                return false;
            if (!match.Matches(codes, codes[index]))
                return false;
            index++;
        }
        return true;
    }
}

/// <summary>A pattern that matches <see cref="CodeInstruction"/> values in a <see cref="CodeMatcher"/>.</summary>
public class CodeMatch : CodeInstruction
{
    /// <summary>The optional name of the match, used with <see cref="CodeMatcher.NamedMatch"/>.</summary>
    public string? name;

    /// <summary>The set of opcodes the instruction must have (empty matches any opcode).</summary>
    public HashSet<OpCode> opcodeSet;

    /// <summary>The acceptable operand values (empty matches any operand).</summary>
    public List<object> operands;

    /// <summary>Offsets of jumps that end at this match.</summary>
    public List<int> jumpsFrom;

    /// <summary>Offsets of jumps that start at this match.</summary>
    public List<int> jumpsTo;

    /// <summary>An optional custom predicate that decides whether an instruction matches.</summary>
    public Func<CodeInstruction, bool>? predicate;

    /// <summary>Gets or sets the opcodes as a list.</summary>
    public List<OpCode> opcodes
    {
        get => new List<OpCode>(opcodeSet);
        set => opcodeSet = value is null ? new HashSet<OpCode>() : new HashSet<OpCode>(value);
    }

    /// <summary>Creates a match for an optional opcode, operand and name.</summary>
    public CodeMatch(OpCode? opcode = null, object? operand = null, string? name = null) : base()
    {
        this.name = name;
        opcodeSet = new HashSet<OpCode>();
        operands = new List<object>();
        jumpsFrom = new List<int>();
        jumpsTo = new List<int>();
        if (opcode.HasValue)
        {
            this.opcode = opcode.Value;
            opcodeSet.Add(opcode.Value);
        }
        if (operand is not null)
            operands.Add(operand);
        this.operand = operand;
    }

    /// <summary>Creates a match that requires one of the given opcodes and optionally an operand.</summary>
    public static CodeMatch WithOpcodes(HashSet<OpCode> opcodes, object? operand = null, string? name = null)
    {
        ArgumentNullException.ThrowIfNull(opcodes);
        CodeMatch match = new CodeMatch(null, operand, name);
        match.opcodeSet = new HashSet<OpCode>(opcodes);
        return match;
    }

    /// <summary>Creates a match that copies the opcode and operand of an instruction.</summary>
    public CodeMatch(CodeInstruction instruction, string? name = null) : this(instruction?.opcode, instruction?.operand, name)
    {
        ArgumentNullException.ThrowIfNull(instruction);
    }

    /// <summary>Creates a match backed by a custom predicate.</summary>
    public CodeMatch(Func<CodeInstruction, bool> predicate, string? name = null) : base()
    {
        ArgumentNullException.ThrowIfNull(predicate);
        this.name = name;
        opcodeSet = new HashSet<OpCode>();
        operands = new List<object>();
        jumpsFrom = new List<int>();
        jumpsTo = new List<int>();
        this.predicate = predicate;
    }

    /// <summary>Creates a match for any form of <c>ldarg</c>.</summary>
    public static CodeMatch IsLdarg(int? n = null) => new CodeMatch(code => code.IsLdarg(n), nameof(IsLdarg));

    /// <summary>Creates a match for any form of <c>ldarga</c>.</summary>
    public static CodeMatch IsLdarga(int? n = null) => new CodeMatch(code => code.IsLdarga(n), nameof(IsLdarga));

    /// <summary>Creates a match for any form of <c>starg</c>.</summary>
    public static CodeMatch IsStarg(int? n = null) => new CodeMatch(code => code.IsStarg(n), nameof(IsStarg));

    /// <summary>Creates a match for any form of <c>ldloc</c>.</summary>
    public static CodeMatch IsLdloc(LocalBuilder? variable = null) => new CodeMatch(code => code.IsLdloc(variable), nameof(IsLdloc));

    /// <summary>Creates a match for any form of <c>stloc</c>.</summary>
    public static CodeMatch IsStloc(LocalBuilder? variable = null) => new CodeMatch(code => code.IsStloc(variable), nameof(IsStloc));

    /// <summary>Creates a match for a call to the given method.</summary>
    public static CodeMatch Calls(MethodInfo method) => new CodeMatch(code => code.Calls(method), nameof(Calls));

    /// <summary>Creates a match for any constant load.</summary>
    public static CodeMatch LoadsConstant() => new CodeMatch(code => code.LoadsConstant(), nameof(LoadsConstant));

    /// <summary>Creates a match for loading an integral constant.</summary>
    public static CodeMatch LoadsConstant(long number) => new CodeMatch(code => code.LoadsConstant(number), nameof(LoadsConstant));

    /// <summary>Creates a match for loading a floating point constant.</summary>
    public static CodeMatch LoadsConstant(double number) => new CodeMatch(code => code.LoadsConstant(number), nameof(LoadsConstant));

    /// <summary>Creates a match for loading an enum constant.</summary>
    public static CodeMatch LoadsConstant(Enum e) => new CodeMatch(code => code.LoadsConstant(e), nameof(LoadsConstant));

    /// <summary>Creates a match for loading a string constant.</summary>
    public static CodeMatch LoadsConstant(string str) => new CodeMatch(code => code.LoadsConstant(str), nameof(LoadsConstant));

    /// <summary>Creates a match for loading a field.</summary>
    public static CodeMatch LoadsField(FieldInfo field, bool byAddress = false) => new CodeMatch(code => code.LoadsField(field, byAddress), nameof(LoadsField));

    /// <summary>Creates a match for storing a field.</summary>
    public static CodeMatch StoresField(FieldInfo field) => new CodeMatch(code => code.StoresField(field), nameof(StoresField));

    /// <summary>Creates a match for loading a local variable.</summary>
    public static CodeMatch LoadsLocal(bool useAddress = false, string? name = null)
        => new CodeMatch(code => useAddress
            ? (code.opcode == OpCodes.Ldloca_S || code.opcode == OpCodes.Ldloca)
            : code.IsLdloc(), name ?? nameof(LoadsLocal));

    /// <summary>Creates a match for storing a local variable.</summary>
    public static CodeMatch StoresLocal(string? name = null) => new CodeMatch(code => code.IsStloc(), name ?? nameof(StoresLocal));

    /// <summary>Creates a match for loading an argument.</summary>
    public static CodeMatch LoadsArgument(bool useAddress = false, string? name = null)
        => new CodeMatch(code => useAddress ? code.IsLdarga() : code.IsLdarg(), name ?? nameof(LoadsArgument));

    /// <summary>Creates a match for storing an argument.</summary>
    public static CodeMatch StoresArgument(string? name = null) => new CodeMatch(code => code.IsStarg(), name ?? nameof(StoresArgument));

    /// <summary>Creates a match for any branch instruction.</summary>
    public static CodeMatch Branches(string? name = null) => new CodeMatch(code => code.Branches(out _), name ?? nameof(Branches));

    /// <summary>Returns a readable representation of the match.</summary>
    public override string ToString() => name ?? base.ToString();

    internal bool Matches(List<CodeInstruction> codes, CodeInstruction instruction)
    {
        if (predicate is not null)
            return predicate(instruction);
        if (opcodeSet is { Count: > 0 } && !opcodeSet.Contains(instruction.opcode))
            return false;
        if (operands is { Count: > 0 } && !operands.Contains(instruction.operand!))
            return false;
        if (labels is { Count: > 0 })
        {
            bool labelFound = false;
            foreach (Label label in labels)
            {
                if (instruction.labels.Contains(label))
                {
                    labelFound = true;
                    break;
                }
            }
            if (!labelFound)
                return false;
        }
        if (blocks is { Count: > 0 })
        {
            bool blockFound = false;
            foreach (ExceptionBlock block in blocks)
            {
                if (instruction.blocks.Contains(block))
                {
                    blockFound = true;
                    break;
                }
            }
            if (!blockFound)
                return false;
        }
        if (jumpsFrom is { Count: > 0 })
        {
            bool jumpFound = false;
            foreach (int index in jumpsFrom)
            {
                if (index >= 0 && index < codes.Count && codes[index].operand is Label label && instruction.labels.Contains(label))
                {
                    jumpFound = true;
                    break;
                }
            }
            if (!jumpFound)
                return false;
        }
        if (jumpsTo is { Count: > 0 })
        {
            if (instruction.operand is not Label label)
                return false;
            bool jumpFound = false;
            foreach (int index in jumpsTo)
            {
                if (index >= 0 && index < codes.Count && codes[index].labels.Contains(label))
                {
                    jumpFound = true;
                    break;
                }
            }
            if (!jumpFound)
                return false;
        }
        return true;
    }
}
