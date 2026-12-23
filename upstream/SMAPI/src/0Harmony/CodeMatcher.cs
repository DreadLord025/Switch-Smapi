using System;
using System.Collections.Generic;
using System.Reflection;
using ILGenerator = System.Reflection.\u0045mit.ILGenerator;
using Label = System.Reflection.\u0045mit.Label;
using LocalBuilder = System.Reflection.\u0045mit.LocalBuilder;
using OpCode = System.Reflection.\u0045mit.OpCode;

namespace HarmonyLib;

/// <summary>A cursor-style helper for searching and editing a list of <see cref="CodeInstruction"/> values in transpilers.</summary>
/// <remarks>
/// The instruction list manipulation is fully functional (pure managed collection operations), but operations that
/// require creating labels or locals need an <see cref="ILGenerator"/> and are rejected when none is available.
/// </remarks>
public class CodeMatcher
{
    private const string NoCodeGenMessage = "Harmony transpiler helpers are not available in the Switch no-JIT build.";

    private readonly List<CodeInstruction> codes;
    private readonly ILGenerator? generator;
    private Dictionary<string, CodeInstruction> lastMatches = new Dictionary<string, CodeInstruction>();
    private string? lastError;
    private MatchDelegate? lastMatchCall;

    private delegate CodeMatcher MatchDelegate();

    /// <summary>The current position in the instruction list, or <c>-1</c> when unset/invalid.</summary>
    public int Pos { get; private set; }

    /// <summary>The number of instructions.</summary>
    public int Length => codes.Count;

    /// <summary>Whether the current position points to a valid instruction.</summary>
    public bool IsValid => Pos >= 0 && Pos < Length;

    /// <summary>Whether the current position is invalid.</summary>
    public bool IsInvalid => !IsValid;

    /// <summary>The number of instructions from the current position to the end.</summary>
    public int Remaining => Length - Math.Max(0, Pos);

    /// <summary>A writable reference to the opcode of the current instruction.</summary>
    public ref OpCode Opcode => ref codes[Pos].opcode;

    /// <summary>A writable reference to the operand of the current instruction.</summary>
    public ref object? Operand => ref codes[Pos].operand;

    /// <summary>A writable reference to the labels of the current instruction.</summary>
    public ref List<Label> Labels => ref codes[Pos].labels;

    /// <summary>A writable reference to the exception blocks of the current instruction.</summary>
    public ref List<ExceptionBlock> Blocks => ref codes[Pos].blocks;

    /// <summary>The instruction at the current position.</summary>
    public CodeInstruction Instruction => codes[Pos];

    /// <summary>Creates an empty matcher with position <c>-1</c>.</summary>
    public CodeMatcher()
    {
        codes = new List<CodeInstruction>();
        Pos = -1;
    }

    /// <summary>Creates a matcher over a sequence of instructions (cloned), optionally with an <see cref="ILGenerator"/> for labels and locals.</summary>
    public CodeMatcher(IEnumerable<CodeInstruction> instructions, ILGenerator? generator = null)
    {
        ArgumentNullException.ThrowIfNull(instructions);
        codes = new List<CodeInstruction>();
        foreach (CodeInstruction instruction in instructions)
            codes.Add(new CodeInstruction(instruction));
        this.generator = generator;
        Pos = -1;
    }

    /// <summary>Creates a copy of this matcher.</summary>
    public CodeMatcher Clone()
    {
        CodeMatcher clone = new CodeMatcher(codes, generator)
        {
            Pos = Pos,
            lastMatches = lastMatches,
            lastError = lastError,
            lastMatchCall = lastMatchCall
        };
        return clone;
    }

    /// <summary>Returns the instruction at an offset relative to the current position.</summary>
    public CodeInstruction InstructionAt(int offset) => codes[Pos + offset];

    /// <summary>Returns the internal instruction list.</summary>
    public List<CodeInstruction> Instructions() => codes;

    /// <summary>Returns the instruction list as an enumeration.</summary>
    public IEnumerable<CodeInstruction> InstructionEnumeration() => codes;

    /// <summary>Returns cloned instructions starting at the current position.</summary>
    public List<CodeInstruction> Instructions(int count)
    {
        List<CodeInstruction> result = codes.GetRange(Pos, count);
        for (int i = 0; i < result.Count; i++)
            result[i] = new CodeInstruction(result[i]);
        return result;
    }

    /// <summary>Returns cloned instructions in the inclusive index range (the bounds are swapped when reversed).</summary>
    public List<CodeInstruction> InstructionsInRange(int start, int end)
    {
        if (start > end)
            (start, end) = (end, start);
        List<CodeInstruction> result = codes.GetRange(start, end - start + 1);
        for (int i = 0; i < result.Count; i++)
            result[i] = new CodeInstruction(result[i]);
        return result;
    }

    /// <summary>Returns cloned instructions in the inclusive range relative to the current position.</summary>
    public List<CodeInstruction> InstructionsWithOffsets(int startOffset, int endOffset) => InstructionsInRange(Pos + startOffset, Pos + endOffset);

    /// <summary>Returns all distinct labels used by a sequence of instructions.</summary>
    public List<Label> DistinctLabels(IEnumerable<CodeInstruction> instructions)
    {
        ArgumentNullException.ThrowIfNull(instructions);
        List<Label> labels = new List<Label>();
        HashSet<Label> seen = new HashSet<Label>();
        foreach (CodeInstruction instruction in instructions)
        {
            foreach (Label label in instruction.labels)
            {
                if (seen.Add(label))
                    labels.Add(label);
            }
        }
        return labels;
    }

    /// <summary>Logs a failure if the current position is invalid; returns whether a failure was logged.</summary>
    public bool ReportFailure(MethodBase? method, Action<string> logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        if (IsValid)
            return false;
        logger($"{lastError ?? "Unexpected code"} in {method?.ToString() ?? "null"}");
        return true;
    }

    /// <summary>Throws <see cref="InvalidOperationException"/> when the current position is invalid.</summary>
    public CodeMatcher ThrowIfInvalid(string explanation)
    {
        ArgumentNullException.ThrowIfNull(explanation);
        if (IsInvalid)
            throw new InvalidOperationException(explanation + " - Current state is invalid");
        return this;
    }

    /// <summary>Throws <see cref="InvalidOperationException"/> when the matches do not match at the current position.</summary>
    public CodeMatcher ThrowIfNotMatch(string explanation, params CodeMatch[] matches)
    {
        ThrowIfInvalid(explanation);
        if (!MatchSequence(Pos, matches))
            throw new InvalidOperationException(explanation + " - Match failed");
        return this;
    }

    /// <summary>Matches forward and throws when no match was found.</summary>
    public CodeMatcher ThrowIfNotMatchForward(string explanation, params CodeMatch[] matches)
    {
        Match(matches, 1, useEnd: false);
        return ThrowIfNotMatch(explanation, matches);
    }

    /// <summary>Matches backwards and throws when no match was found.</summary>
    public CodeMatcher ThrowIfNotMatchBack(string explanation, params CodeMatch[] matches)
    {
        Match(matches, -1, useEnd: false);
        return ThrowIfNotMatch(explanation, matches);
    }

    /// <summary>Throws <see cref="InvalidOperationException"/> when a state predicate returns <c>false</c>.</summary>
    public CodeMatcher ThrowIfFalse(string explanation, Func<CodeMatcher, bool> stateCheckFunc)
    {
        ArgumentNullException.ThrowIfNull(stateCheckFunc);
        ThrowIfInvalid(explanation);
        if (!stateCheckFunc(this))
            throw new InvalidOperationException(explanation + " - Check function returned false");
        return this;
    }

    /// <summary>Replaces the instruction at the current position.</summary>
    public CodeMatcher SetInstruction(CodeInstruction instruction)
    {
        codes[Pos] = instruction;
        return this;
    }

    /// <summary>Replaces the instruction at the current position and advances.</summary>
    public CodeMatcher SetInstructionAndAdvance(CodeInstruction instruction)
    {
        SetInstruction(instruction);
        Pos++;
        return this;
    }

    /// <summary>Sets the opcode and operand of the current instruction.</summary>
    public CodeMatcher Set(OpCode opcode, object? operand)
    {
        Opcode = opcode;
        Operand = operand;
        return this;
    }

    /// <summary>Sets the opcode and operand of the current instruction and advances.</summary>
    public CodeMatcher SetAndAdvance(OpCode opcode, object? operand)
    {
        Set(opcode, operand);
        Pos++;
        return this;
    }

    /// <summary>Sets the opcode of the current instruction and advances.</summary>
    public CodeMatcher SetOpcodeAndAdvance(OpCode opcode)
    {
        Opcode = opcode;
        Pos++;
        return this;
    }

    /// <summary>Sets the operand of the current instruction and advances.</summary>
    public CodeMatcher SetOperandAndAdvance(object? operand)
    {
        Operand = operand;
        Pos++;
        return this;
    }

    /// <summary>Declares a new local variable on the underlying <see cref="ILGenerator"/>.</summary>
    /// <exception cref="NotSupportedException">Thrown when the matcher has no <see cref="ILGenerator"/>.</exception>
    public CodeMatcher DeclareLocal(Type variableType, out LocalBuilder localVariable)
    {
        if (generator is null)
            throw new NotSupportedException(NoCodeGenMessage);
        localVariable = generator.DeclareLocal(variableType);
        return this;
    }

    /// <summary>Defines a new label on the underlying <see cref="ILGenerator"/>.</summary>
    /// <exception cref="NotSupportedException">Thrown when the matcher has no <see cref="ILGenerator"/>.</exception>
    public CodeMatcher DefineLabel(out Label label)
    {
        if (generator is null)
            throw new NotSupportedException(NoCodeGenMessage);
        label = generator.DefineLabel();
        return this;
    }

    /// <summary>Creates a label at the current position.</summary>
    public CodeMatcher CreateLabel(out Label label)
    {
        DefineLabel(out label);
        Labels.Add(label);
        return this;
    }

    /// <summary>Creates a label at a position.</summary>
    public CodeMatcher CreateLabelAt(int position, out Label label)
    {
        DefineLabel(out label);
        AddLabelsAt(position, new[] { label });
        return this;
    }

    /// <summary>Creates a label at a position relative to the current position.</summary>
    public CodeMatcher CreateLabelWithOffsets(int offset, out Label label) => CreateLabelAt(Pos + offset, out label);

    /// <summary>Adds labels to the current position.</summary>
    public CodeMatcher AddLabels(IEnumerable<Label> labels) => AddLabelsAt(Pos, labels);

    /// <summary>Adds labels at a position.</summary>
    public CodeMatcher AddLabelsAt(int position, IEnumerable<Label> labels)
    {
        ArgumentNullException.ThrowIfNull(labels);
        codes[position].labels.AddRange(labels);
        return this;
    }

    /// <summary>Sets a jump to a destination index by creating a label there.</summary>
    public CodeMatcher SetJumpTo(OpCode opcode, int destination, out Label label)
    {
        CreateLabelAt(destination, out label);
        Set(opcode, label);
        return this;
    }

    /// <summary>Inserts instructions at the current position.</summary>
    public CodeMatcher Insert(params CodeInstruction[] instructions)
    {
        codes.InsertRange(Pos, instructions);
        return this;
    }

    /// <summary>Inserts an enumeration of instructions at the current position.</summary>
    public CodeMatcher Insert(IEnumerable<CodeInstruction> instructions)
    {
        codes.InsertRange(Pos, instructions);
        return this;
    }

    /// <summary>Inserts a branch to a destination index at the current position.</summary>
    public CodeMatcher InsertBranch(OpCode opcode, int destination)
    {
        CreateLabelAt(destination, out Label label);
        codes.Insert(Pos, new CodeInstruction(opcode, label));
        return this;
    }

    /// <summary>Inserts instructions at the current position and advances past each one.</summary>
    public CodeMatcher InsertAndAdvance(params CodeInstruction[] instructions)
    {
        foreach (CodeInstruction instruction in instructions)
        {
            Insert(instruction);
            Pos++;
        }
        return this;
    }

    /// <summary>Inserts an enumeration of instructions at the current position and advances past each one.</summary>
    public CodeMatcher InsertAndAdvance(IEnumerable<CodeInstruction> instructions)
    {
        foreach (CodeInstruction instruction in instructions)
            InsertAndAdvance(instruction);
        return this;
    }

    /// <summary>Inserts a branch to a destination index at the current position and advances past it.</summary>
    public CodeMatcher InsertBranchAndAdvance(OpCode opcode, int destination)
    {
        InsertBranch(opcode, destination);
        Pos++;
        return this;
    }

    /// <summary>Removes the instruction at the current position.</summary>
    public CodeMatcher RemoveInstruction()
    {
        codes.RemoveAt(Pos);
        return this;
    }

    /// <summary>Removes instructions starting at the current position.</summary>
    public CodeMatcher RemoveInstructions(int count)
    {
        codes.RemoveRange(Pos, count);
        return this;
    }

    /// <summary>Removes all instructions in the inclusive index range (the bounds are swapped when reversed).</summary>
    public CodeMatcher RemoveInstructionsInRange(int start, int end)
    {
        if (start > end)
            (start, end) = (end, start);
        codes.RemoveRange(start, end - start + 1);
        return this;
    }

    /// <summary>Removes all instructions in the inclusive range relative to the current position.</summary>
    public CodeMatcher RemoveInstructionsWithOffsets(int startOffset, int endOffset) => RemoveInstructionsInRange(Pos + startOffset, Pos + endOffset);

    /// <summary>Moves the current position by an offset.</summary>
    public CodeMatcher Advance(int offset)
    {
        Pos += offset;
        if (!IsValid)
            SetOutOfBounds(offset);
        return this;
    }

    /// <summary>Moves the current position to the start.</summary>
    public CodeMatcher Start()
    {
        Pos = 0;
        return this;
    }

    /// <summary>Moves the current position to the end.</summary>
    public CodeMatcher End()
    {
        Pos = Length - 1;
        return this;
    }

    /// <summary>Searches forward from the current position for an instruction matching a predicate.</summary>
    public CodeMatcher SearchForward(Func<CodeInstruction, bool> predicate) => Search(predicate, 1);

    /// <summary>Searches backwards from the current position for an instruction matching a predicate.</summary>
    public CodeMatcher SearchBackwards(Func<CodeInstruction, bool> predicate) => Search(predicate, -1);

    /// <summary>Matches forward and positions at the beginning of the matching sequence.</summary>
    public CodeMatcher MatchStartForward(params CodeMatch[] matches) => Match(matches, 1, useEnd: false);

    /// <summary>Matches forward and positions at the end of the matching sequence.</summary>
    public CodeMatcher MatchEndForward(params CodeMatch[] matches) => Match(matches, 1, useEnd: true);

    /// <summary>Matches backwards and positions at the beginning of the matching sequence.</summary>
    public CodeMatcher MatchStartBackwards(params CodeMatch[] matches) => Match(matches, -1, useEnd: false);

    /// <summary>Matches backwards and positions at the end of the matching sequence.</summary>
    public CodeMatcher MatchEndBackwards(params CodeMatch[] matches) => Match(matches, -1, useEnd: true);

    /// <summary>Repeats the last match operation after applying an action to each match until the matcher becomes invalid.</summary>
    public CodeMatcher Repeat(Action<CodeMatcher> matchAction, Action<string>? notFoundAction = null)
    {
        ArgumentNullException.ThrowIfNull(matchAction);
        int count = 0;
        if (lastMatchCall is null)
            throw new InvalidOperationException("No previous Match operation - cannot repeat");
        while (IsValid)
        {
            matchAction(this);
            lastMatchCall();
            count++;
        }
        lastMatchCall = null;
        if (count == 0 && notFoundAction is not null)
            notFoundAction(lastError ?? string.Empty);
        return this;
    }

    /// <summary>Returns the instruction captured by the named code match during the last match operation.</summary>
    public CodeInstruction NamedMatch(string name) => lastMatches[name];

    private void FixStart() => Pos = Math.Max(0, Pos);

    private void SetOutOfBounds(int offset) => Pos = offset <= 0 ? -1 : Length;

    private CodeMatcher Search(Func<CodeInstruction, bool> predicate, int direction)
    {
        FixStart();
        while (IsValid && !predicate(Instruction))
            Pos += direction;
        lastError = IsInvalid ? $"Cannot find {predicate}" : null;
        return this;
    }

    private CodeMatcher Match(CodeMatch[] matches, int direction, bool useEnd)
    {
        ArgumentNullException.ThrowIfNull(matches);
        lastMatchCall = () =>
        {
            FixStart();
            while (IsValid)
            {
                if (MatchSequence(Pos, matches))
                {
                    if (useEnd)
                        Pos = Pos + matches.Length - 1;
                    break;
                }
                Pos += direction;
            }
            lastError = IsInvalid ? "Cannot find " + matches.Join() : null;
            return this;
        };
        lastMatchCall();
        return this;
    }

    private bool MatchSequence(int start, CodeMatch[] matches)
    {
        if (start < 0)
            return false;
        lastMatches = new Dictionary<string, CodeInstruction>();
        int index = start;
        foreach (CodeMatch match in matches)
        {
            if (index >= Length || !match.Matches(codes, codes[index]))
                return false;
            if (match.name is not null)
                lastMatches.Add(match.name, codes[index]);
            index++;
        }
        return true;
    }
}
