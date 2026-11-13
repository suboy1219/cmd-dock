using System.Windows;
using System.Windows.Controls;
using CmdDock.Terminal;

namespace CmdDock.Controls;

public abstract class PaneNode
{
    public SplitPane? Parent { get; set; }

    public abstract IEnumerable<TerminalPane> Leaves();
}

public sealed class TerminalPane : PaneNode
{
    public TerminalPane(TerminalSession session, TerminalView view, Border container)
    {
        Session = session;
        View = view;
        Container = container;
    }

    public TerminalSession Session { get; }
    public TerminalView View { get; }
    public Border Container { get; }

    public override IEnumerable<TerminalPane> Leaves()
    {
        yield return this;
    }
}

public sealed class SplitPane : PaneNode
{
    public SplitPane(Orientation orientation)
    {
        Orientation = orientation;
    }

    public Orientation Orientation { get; }
    public PaneNode First { get; set; } = null!;
    public PaneNode Second { get; set; } = null!;
    public Grid? Host { get; set; }

    public override IEnumerable<TerminalPane> Leaves()
    {
        foreach (var leaf in First.Leaves())
        {
            yield return leaf;
        }

        foreach (var leaf in Second.Leaves())
        {
            yield return leaf;
        }
    }
}
