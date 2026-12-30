using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using Tessera.Canvas;
using Tessera.Exchange;

static class GestureChecks
{
    public static void Run()
    {
        var board = new Board();
        var view = new BoardView(board);
        var host = new Window { Content = view, Width = 720, Height = 540 };
        host.Show();
        Dispatcher.UIThread.RunJobs();
        void Gesture(Tool mode, params Point[] path)
        {
            view.Tool = mode;
            host.MouseDown(path[0], MouseButton.Left);
            foreach (var p in path.Skip(1)) host.MouseMove(p, RawInputModifiers.LeftMouseButton);
            using var frame = host.CaptureRenderedFrame() ?? throw new Exception("Gesture preview");
            host.MouseUp(path[^1], MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }
        Gesture(Tool.Recognize, new(50,50), new(220,51), new(219,150), new(49,149), new(51,50));
        if (board.Cards.Count != 1 || board.Cards[0].Shape != "rectangle" || board.Cards[0].Box.Width != 171) throw new Exception("Recognize rectangle");
        Gesture(Tool.Recognize, Enumerable.Range(0, 41).Select(i => new Point(400 + 60 * Math.Cos(Math.Tau*i/40), 120 + 45 * Math.Sin(Math.Tau*i/40))).ToArray());
        if (board.Cards.Count != 2 || board.Cards[1].Shape != "ellipse") throw new Exception("Recognize ellipse");
        var before = board.Serialize();
        Gesture(Tool.Recognize, new(70,80), new(100,300), new(400,200), new(450,130));
        Gesture(Tool.Recognize, new(70,80), new(340,300), new(70,300), new(340,80), new(70,80));
        Gesture(Tool.Laser, new(50,90), new(240,150), new(400,210));
        if (board.Serialize() != before) throw new Exception("Unrecognized gestures and laser must leave document unchanged");
        Gesture(Tool.Lasso, new(20,30), new(480,30), new(170,170), new(20,180), new(20,30));
        if (view.Selection?.Shape != "rectangle") throw new Exception("Lasso polygon");
        view.BucketColor = "#AF3456";
        Gesture(Tool.Bucket, new(120,100), new(120,100));
        if (board.Cards[0].FillColor != view.BucketColor || board.Cards[0].FillOpacity != 100) throw new Exception("Fill transparent shape");
        board.Undo();
        if (board.Serialize() != before) throw new Exception("Undo bucket");
        void FitOutline(string shape, params (double X, double Y)[] outline)
        {
            var count = board.Cards.Count;
            Gesture(Tool.Recognize, outline.Reverse().Append(outline[^1])
                .Select(p => new Point(230 + 160 * p.X, 230 + 120 * p.Y)).ToArray());
            if (board.Cards.Count != count + 1 || board.Cards[^1].Shape != shape) throw new Exception("Recognize " + shape);
        }
        FitOutline("triangle", (.5,0), (1,1), (0,1));
        FitOutline("diamond", (.5,0), (1,.5), (.5,1), (0,.5));
        FitOutline("hexagon", (.2,0), (.8,0), (1,.5), (.8,1), (.2,1), (0,.5));
        FitOutline("pentagon", (.5,0), (1,.38), (.81,1), (.19,1), (0,.38));
        FitOutline("star", (.5,0), (.64,.36), (1,.38), (.72,.63), (.81,1), (.5,.8), (.19,1), (.28,.63), (0,.38), (.36,.36));
        FitOutline("arrow", (0,.3), (.55,.3), (.55,0), (1,.5), (.55,1), (.55,.7), (0,.7));
        FitOutline("cross", (0,.33), (.33,.33), (.33,0), (.67,0), (.67,.33), (1,.33), (1,.67), (.67,.67), (.67,1), (.33,1), (.33,.67), (0,.67));
        host.Close();
    }
}
