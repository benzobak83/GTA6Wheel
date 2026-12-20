using Xunit;

namespace GTA6Wheel.Tests;

public sealed class BindingEditorTests
{
    private static readonly bool[] Released = [false, false, false];

    [Fact]
    public void TestingButtonsAndHoldingThemAtSelectionCannotOverwriteAnAction()
    {
        var editor = new BindingEditor(new(WheelButtons.Defaults(false)));
        Assert.False(editor.Capture([true]));
        editor.Begin(2, [true]);
        Assert.False(editor.Capture([true]));
        Assert.False(editor.Capture(Released));
        Assert.False(editor.Capture([true, true]));
        Assert.False(editor.Capture([false, true]));
        Assert.False(editor.Changed);
        editor.Capture(Released);
        Assert.True(editor.Capture([false, true]));
        Assert.Equal(2, editor[2]);
        Assert.False(editor.Listening);
        Assert.False(editor.Capture([true]));
        Assert.Equal(2, editor[2]);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public void ConflictsWaitForAChoiceAndUndoInOneStep(bool swap, int expectedOldAction)
    {
        var original = new WheelSettings(WheelButtons.Defaults(true), true);
        var editor = new BindingEditor(original);
        editor.Begin(0, Released);
        Assert.True(editor.Capture([false, true]));
        Assert.Equal(1, editor.Conflict);
        Assert.False(editor.Changed);
        Assert.False(editor.Capture([false, false, true]));
        editor.Resolve(swap);
        var result = editor.Snapshot();
        Assert.True(WheelButtons.Valid(result.Mapping));
        Assert.Equal(2, result.Mapping[0]);
        Assert.Equal(expectedOldAction, result.Mapping[1]);
        Assert.Equal(1, original.Mapping[0]);
        editor.Undo();
        Assert.False(editor.Changed);
        Assert.False(editor.CanUndo);
        Assert.Equal(2, result.Mapping[0]);
    }

    [Fact]
    public void CancelAndReassigningTheSameButtonDoNotCreateHistory()
    {
        var editor = new BindingEditor(new(WheelButtons.Defaults(true)));
        editor.Begin(1, Released);
        editor.Capture([true]);
        editor.Cancel();
        Assert.False(editor.Capture([false, false, true]));
        editor.Begin(1, Released);
        editor.Capture([false, true]);
        Assert.Equal(-1, editor.Target);
        Assert.False(editor.CanUndo);
        Assert.False(editor.Changed);
    }

    [Fact]
    public void ResetChangesOnlyButtonsAndKeepsAutomaticPov()
    {
        var editor = new BindingEditor(new(WheelButtons.Defaults(false)));
        bool[] down = new bool[128];
        editor.Begin(13, down);
        down[127] = true;
        Assert.True(editor.Capture(down));
        editor.Invert(true);
        Assert.Equal(9u << 11, WheelButtons.Map(down, 9000, editor.Snapshot().Mapping));
        editor.Reset(false);
        Assert.True(editor.Inverted);
        Assert.Equal(8u << 11, WheelButtons.Map(down, 9000, editor.Snapshot().Mapping));
        editor.Undo();
        Assert.Equal(128, editor[13]);
        editor.Clear(13);
        Assert.Equal(0, editor[13]);
        editor.Undo();
        editor.Undo();
        Assert.False(editor.Inverted);
        Assert.Equal(128, editor[13]);
    }
}
