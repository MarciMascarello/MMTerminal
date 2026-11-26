using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace MMTerminal.Ui;

/// <summary>
/// Drag-and-drop hint: on a tree row a line above or below it, or an outline for "drop inside";
/// on a tab a line at its left or right edge.
/// </summary>
public sealed class InsertionAdorner : Adorner
{
    public enum Mode { Before, After, Inside, Left, Right }

    private readonly Pen _pen;
    private Mode _mode;

    public InsertionAdorner(UIElement adorned, Brush brush) : base(adorned)
    {
        _pen = new Pen(brush, 2);
        _pen.Freeze();
        IsHitTestVisible = false;
    }

    public void SetMode(Mode mode)
    {
        if (_mode == mode) return;
        _mode = mode;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var size = AdornedElement.RenderSize;
        switch (_mode)
        {
            case Mode.Before:
                dc.DrawLine(_pen, new Point(0, 1), new Point(size.Width, 1));
                break;
            case Mode.After:
                dc.DrawLine(_pen, new Point(0, size.Height - 1), new Point(size.Width, size.Height - 1));
                break;
            case Mode.Left:
                dc.DrawLine(_pen, new Point(1, 0), new Point(1, size.Height));
                break;
            case Mode.Right:
                dc.DrawLine(_pen, new Point(size.Width - 1, 0), new Point(size.Width - 1, size.Height));
                break;
            default:
                dc.DrawRoundedRectangle(null, _pen, new Rect(1, 1, Math.Max(0, size.Width - 2), Math.Max(0, size.Height - 2)), 3, 3);
                break;
        }
    }
}
