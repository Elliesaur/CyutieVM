using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Emit.Keys;
using CyutieVM.Core.Generate.Meaning;
using Xunit;

namespace CyutieVM.Tests;

public sealed class SealedTextsTests
{
    private const int Open = 0;
    private const int Locked = 1;

    private static readonly PooledText Hidden = new(11, 100, 101, "hidden");
    private static readonly PooledText Shared = new(12, 200, 201, "shared");
    private static readonly PooledText Copied = new(13, 300, 301, "copied");
    private static readonly PooledText CopiedByBoth = new(14, 400, 401, "by both");

    private static readonly PooledRun HiddenRun = new(500, [7, 8, 9]);
    private static readonly PooledRun SharedRun = new(600, [1, 2, 3]);

    private int _next;

    [Fact]
    public void WhatOnlyALockedProgramUsesWaitsForTheSecret()
    {
        var texts = Seal();

        Assert.Equal([0, 2], texts.LockedTexts.Order());
        Assert.True(texts.IsLocked(HiddenRun));
        Assert.False(texts.IsLocked(SharedRun));

        var positions = texts.LockedCells(Locked).Select(cell => cell.Position).ToList();
        Assert.Equal(
            [.. Enumerable.Range(100, 7), .. Enumerable.Range(300, 7), .. Enumerable.Range(500, 3)],
            positions.Order().Select(position => (int)position));
    }

    [Fact]
    public void LettersAProgramCopiesAreStagedOpenAndOthersSealed()
    {
        var cells = Seal().LockedCells(Locked).ToDictionary(cell => cell.Position, cell => cell.Value);

        Assert.Equal("copied", string.Concat(Enumerable.Range(301, 6).Select(at => (char)cells[at])));
        Assert.NotEqual("hidden", string.Concat(Enumerable.Range(101, 6).Select(at => (char)cells[at])));
    }

    private SealedTexts Seal()
    {
        MeaningProgram[] programs =
        [
            Program(Open, Text(Shared), Cell(401), Number(600)),
            Program(Locked, Text(Hidden), Text(Shared), Cell(302), Cell(402), Number(500), Number(600))
        ];

        return new SealedTexts(
            42,
            [Hidden, Shared, Copied, CopiedByBoth],
            [HiddenRun, SharedRun],
            programs,
            new LockedPrograms("secret", [Locked]));
    }

    private MeaningOp Text(PooledText text)
    {
        return Operation(MeaningEffect.Return, MeaningValue.Pooling(_next++, WordMasks.Word, text.Reference));
    }

    // A copied letter is read at the start of its text plus a distance.
    private MeaningOp Cell(long address)
    {
        return Operation(MeaningEffect.Add, Constant(address - 1), Constant(1));
    }

    private MeaningOp Number(long number)
    {
        return Operation(MeaningEffect.Return, Constant(number));
    }

    private MeaningValue Constant(long bits)
    {
        return new MeaningValue(_next++, WordMasks.Word, bits);
    }

    private static MeaningOp Operation(MeaningEffect effect, params MeaningValue[] operands)
    {
        return new MeaningOp { Effect = effect, Operands = operands };
    }

    private static MeaningProgram Program(int id, params MeaningOp[] operations)
    {
        return new MeaningProgram { Id = id, Parameters = [], Operations = operations };
    }
}
