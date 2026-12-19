// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using WpfNt.Platform.Diagnostics;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;

namespace WpfNt.Modern.Tests.Planning;

/// <summary>KanbanBoard: binding, moves, WIP limits, drag and drop, keyboard, More, large lanes, snapshots.</summary>
public sealed class KanbanBoardTests : ModernTest
{
    public sealed class Job : INotifyPropertyChanged
    {
        private string _status = "";

        public event PropertyChangedEventHandler PropertyChanged;

        public string Title { get; set; } = "";

        public string Status
        {
            get => _status;
            set
            {
                _status = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Status)));
            }
        }

        public string Tag { get; set; } = "";

        public string Tone { get; set; } = "";

        public string Owner { get; set; } = "";

        public string Meta { get; set; } = "";

        public double? Progress { get; set; }

        public int Order { get; set; }
    }

    private static KanbanBoard NewBoard() => new()
    {
        TitleMember = "Title",
        StatusMember = "Status",
        TagMember = "Tag",
        TagToneMember = "Tone",
        AvatarMember = "Owner",
        MetaMember = "Meta",
        ProgressMember = "Progress",
        OrderMember = "Order",
    };

    private static (KanbanBoard Board, List<Job> Jobs) CreateBoard()
    {
        KanbanBoard board = NewBoard();
        board.Columns.Add(new KanbanColumn { Text = "Backlog", Value = "todo", Tone = MeterTone.Neutral });
        board.Columns.Add(new KanbanColumn { Text = "In progress", Value = "doing", Tone = MeterTone.Primary, WipLimit = 3 });
        board.Columns.Add(new KanbanColumn { Text = "Review", Value = "review", Tone = MeterTone.Warning });
        board.Columns.Add(new KanbanColumn { Text = "Done", Value = "done", Tone = MeterTone.Success });
        List<Job> jobs = new()
        {
            new() { Title = "Design the login page", Status = "todo", Tag = "Design", Tone = "Primary", Owner = "Ada Lovelace", Meta = "UX-112", Order = 0 },
            new() { Title = "Database migration", Status = "todo", Tag = "Backend", Tone = "Warning", Owner = "Alan Turing", Order = 1 },
            new() { Title = "Write release notes", Status = "todo", Meta = "DOC-7", Order = 2 },
            new() { Title = "Payment provider", Status = "doing", Tag = "Urgent", Tone = "Danger", Owner = "Grace Hopper", Progress = 60, Meta = "PAY-31", Order = 0 },
            new() { Title = "Search indexing", Status = "doing", Tag = "Backend", Tone = "Neutral", Progress = 25, Order = 1 },
            new() { Title = "Accessibility audit", Status = "review", Tag = "QA", Tone = "Success", Owner = "Linus Torvalds", Order = 0 },
            new() { Title = "Dark mode", Status = "done", Tag = "Design", Tone = "Primary", Progress = 100, Order = 0 },
        };
        board.DataSource = jobs;
        return (board, jobs);
    }

    /// <summary>The gallery board (wisej gallery.js).</summary>
    private static KanbanBoard CreateGalleryBoard()
    {
        KanbanBoard board = NewBoard();
        board.ColumnWidth = 200;
        board.Columns.Add(new KanbanColumn { Text = "To do", Value = "todo", Tone = MeterTone.Neutral, WipLimit = 5 });
        board.Columns.Add(new KanbanColumn { Text = "In progress", Value = "doing", Tone = MeterTone.Primary, WipLimit = 4 });
        board.Columns.Add(new KanbanColumn { Text = "Review", Value = "review", Tone = MeterTone.Warning, WipLimit = 3 });
        board.Columns.Add(new KanbanColumn { Text = "Done", Value = "done", Tone = MeterTone.Success });
        var jobs = new List<Job>();
        void Add(string status, string title, string tag, string tone, string owner, string meta, double progress) =>
            jobs.Add(new Job { Status = status, Title = title, Tag = tag, Tone = tone, Owner = owner, Meta = meta, Progress = progress, Order = jobs.Count(j => j.Status == status) });
        Add("todo", "Draft launch brief", "Content", "Primary", "Maya Chen", "Today · High priority", 10);
        Add("todo", "Plan user interviews", "Research", "Warning", "Eli Morgan", "Tomorrow · 6 people", 0);
        Add("todo", "Update help center", "Support", "Success", "Sofia Rivera", "Sep 30 · 4 articles", 5);
        Add("doing", "Build landing page", "Development", "Primary", "Noah Patel", "Today · Sprint 12", 65);
        Add("doing", "Design onboarding", "Design", "Warning", "Ava Brooks", "Tomorrow · 3 screens", 45);
        Add("doing", "Fix sign-in flow", "Bug fix", "Danger", "Leo Martin", "Today · High priority", 80);
        Add("review", "Review mobile layout", "Quality", "Success", "Sofia Rivera", "Today · Ready for QA", 90);
        Add("review", "Approve campaign", "Marketing", "Primary", "Maya Chen", "Tomorrow · 2 approvals", 85);
        Add("done", "Plan release rollout", "Launch", "Success", "Eli Morgan", "Yesterday · Approved", 100);
        Add("done", "Publish API guide", "Documentation", "Neutral", "Noah Patel", "Sep 24 · Published", 100);
        Add("done", "Refresh brand assets", "Design", "Warning", "Ava Brooks", "Sep 23 · Delivered", 100);
        board.DataSource = jobs;
        return board;
    }

    private static Point Local(KanbanBoard board, Rect r, double dx, double dy) => PointIn(board, new Point(r.X + dx, r.Y + dy));

    [Test]
    public void Defaults_AndValidation()
    {
        var board = new KanbanBoard();
        Equal("Status", board.StatusMember);
        Equal("Title", board.TitleMember);
        Equal("", board.OrderMember);
        Equal(260, board.ColumnWidth);
        Equal(20, board.MaxVisibleCards);
        True(board.AllowDrag && board.AllowReorder && board.AutoSizeColumns);
        Throws<ArgumentException>(() => board.ColumnWidth = 100);
        Throws<ArgumentException>(() => board.MaxVisibleCards = 0);
        Throws<ArgumentException>(() => board.CardTemplate = typeof(Button));
        var job = new Job();
        Throws<ArgumentException>(() => board.DataSource = new List<Job> { job, job });
        Equal<object>(null, board.DataSource);
        board.StatusMember = null;
        Equal("", board.StatusMember);
    }

    [Test]
    public void MoveCard_WritesStatusAndOrder_AndRaisesEvents()
    {
        (KanbanBoard board, List<Job> jobs) = CreateBoard();
        Host(board, 900, 420);
        List<string> log = new();
        board.CardMoving += (s, e) => log.Add($"moving {((Job)e.Item).Title} {e.OldColumn.Value}->{e.Column.Value} {e.Index}");
        board.CardMoved += (s, e) => log.Add($"moved {((Job)e.Item).Title}");

        True(board.MoveCard(jobs[0], board.Columns[2], 0));
        Equal("review", jobs[0].Status);
        Equal(0, jobs[0].Order);
        Equal(1, jobs[5].Order);
        Equal("moving Design the login page todo->review 0|moved Design the login page", string.Join("|", log));

        // Cancel rejects the move.
        board.CardMoving += (s, e) => e.Cancel = e.Column.Value == "done";
        True(!board.MoveCard(jobs[1], board.Columns[3]));
        Equal("todo", jobs[1].Status);
        DoEvents();
    }

    [Test]
    public void WipLimit_RejectsMoves()
    {
        (KanbanBoard board, List<Job> jobs) = CreateBoard();
        Host(board, 900, 420);
        int exceeded = 0;
        board.WipLimitExceeded += (s, e) => exceeded++;
        True(board.MoveCard(jobs[0], board.Columns[1]));
        True(!board.MoveCard(jobs[1], board.Columns[1]));
        Equal(1, exceeded);
        Equal("todo", jobs[1].Status);
        DoEvents();
    }

    [Test]
    public void DragCardToAnotherColumn_MovesIt_AndCancelKeepsIt()
    {
        (KanbanBoard board, List<Job> jobs) = CreateBoard();
        HeadlessWindow window = Host(board, 900, 420);
        Point card = Local(board, board.GetCardBounds(jobs[2]), 30, 20);
        Rect review = board.GetCardBounds(jobs[5]);
        Point drop = Local(board, review, 40, review.Height + 40);
        int moving = 0;
        board.CardMoving += (s, e) => moving++;

        window.MouseMove(card.X, card.Y);
        window.MouseDown(card.X, card.Y);
        window.MouseMove(card.X + 20, card.Y + 5);
        window.MouseMove(drop.X, drop.Y - 10);
        window.MouseMove(drop.X, drop.Y);
        DoEvents();
        True(board.IsMouseCaptured, "the board captures the mouse while dragging");
        Equal(board.Columns[2], board.DropTarget);
        SchedulerViewTests.SnapshotFresh(window, board, "KanbanBoard.dragging");
        window.MouseUp(drop.X, drop.Y);
        DoEvents();
        Equal(1, moving);
        Equal("review", jobs[2].Status);
        Equal(1, jobs[2].Order);
        True(!board.IsMouseCaptured);

        // A canceled drop leaves the record unchanged.
        board.CardMoving += (s, e) => e.Cancel = true;
        Point from = Local(board, board.GetCardBounds(jobs[1]), 30, 20);
        Rect done = board.GetCardBounds(jobs[6]);
        Point to = Local(board, done, 30, done.Height + 30);
        window.Drag(from.X, from.Y, to.X, to.Y);
        DoEvents();
        Equal("todo", jobs[1].Status);
    }

    [Test]
    public void ReorderWithinColumn_ByDragging()
    {
        (KanbanBoard board, List<Job> jobs) = CreateBoard();
        HeadlessWindow window = Host(board, 900, 420);
        Point from = Local(board, board.GetCardBounds(jobs[0]), 30, 20);
        Rect last = board.GetCardBounds(jobs[2]);
        Point to = Local(board, last, 30, last.Height - 5);
        window.Drag(from.X, from.Y, to.X, to.Y, 12);
        DoEvents();
        Equal("todo", jobs[0].Status);
        Equal(2, jobs[0].Order);
        Equal(0, jobs[1].Order);
        Equal(1, jobs[2].Order);
    }

    [Test]
    public void ClickDoubleClickAndKeyboard()
    {
        (KanbanBoard board, List<Job> jobs) = CreateBoard();
        HeadlessWindow window = Host(board, 900, 420);
        List<string> log = new();
        board.CardClick += (s, e) => log.Add("click " + ((Job)e.Item).Title);
        board.CardDoubleClick += (s, e) => log.Add("double " + ((Job)e.Item).Title);
        Point p = Local(board, board.GetCardBounds(jobs[3]), 20, 20);
        window.Click(p.X, p.Y);
        DoEvents();
        Equal("click Payment provider", string.Join("|", log));
        window.DoubleClick(p.X, p.Y);
        DoEvents();
        True(log.Contains("double Payment provider"));
        True(board.IsKeyboardFocused);

        // Down focuses the next card of the lane; Enter activates it; Alt+Right moves it to the next lane.
        log.Clear();
        window.Key(OrgChartTests.VK_DOWN);
        window.Key(OrgChartTests.VK_RETURN);
        Equal("click Search indexing", string.Join("|", log));
        window.Key(OrgChartTests.VK_RIGHT, KeyModifiers.Alt);
        DoEvents();
        Equal("review", jobs[4].Status);
    }

    [Test]
    public void MoreButton_ExpandsColumn_AndWheelScrollsLane_With2000Cards()
    {
        KanbanBoard board = new() { MaxVisibleCards = 5 };
        board.Columns.Add(new KanbanColumn { Text = "Todo", Value = "todo" });
        board.Columns.Add(new KanbanColumn { Text = "Done", Value = "done" });
        List<Job> jobs = Enumerable.Range(0, 2000).Select(i => new Job { Title = "Task " + i, Status = "todo" }).ToList();
        board.DataSource = jobs;
        HeadlessWindow window = Host(board, 600, 400);
        Rect more = board.GetMoreButtonBounds(board.Columns[0]);
        True(!more.IsEmpty);
        Point m = Local(board, more, 10, 10);
        var watch = Stopwatch.StartNew();
        window.Click(m.X, m.Y);
        DoEvents();
        long expand = watch.ElapsedMilliseconds;
        True(board.GetMoreButtonBounds(board.Columns[0]).IsEmpty);
        Rect first = board.GetCardBounds(jobs[0]);
        Point f = Local(board, first, 10, 10);
        watch.Restart();
        for (int i = 0; i < 20; i++)
        {
            window.Wheel(f.X, f.Y, -3);
            DoEvents();
        }

        long wheel = watch.ElapsedMilliseconds;
        True(board.GetCardBounds(jobs[0]).Y < first.Y);

        // Drag a card of the 2000 into the other lane.
        Rect visible = board.GetCardBounds(jobs.First(j => board.GetCardBounds(j) is { IsEmpty: false } r && r.Y > 60));
        Point from = Local(board, visible, 20, 20);
        Rect doneLane = new(PointIn(board, new Point(330, 80)), new Size(1, 1));
        watch.Restart();
        window.Drag(from.X, from.Y, doneLane.X, doneLane.Y, 10);
        DoEvents();
        long drag = watch.ElapsedMilliseconds;
        Equal(1, jobs.Count(j => j.Status == "done"));
        SchedulerViewTests.SnapshotFresh(window, board, "KanbanBoard.many");
        True(expand < Budget(3000), $"expanding 2000 cards took {expand}ms");
        True(wheel < Budget(4000), $"20 wheel scrolls took {wheel}ms");
        True(drag < Budget(4000), $"dragging among 2000 cards took {drag}ms");
    }

    private static readonly Type WindowTarget = typeof(System.Windows.Media.Visual).Assembly.GetType("MS.Internal.WpfNt.Composition.Resources.WindowRenderTargetResource", throwOnError: true)!;

    private static bool Verify
    {
        get => (bool)WindowTarget.GetProperty("VerifyDirtyRegions", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        set => WindowTarget.GetProperty("VerifyDirtyRegions", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, value);
    }

    private static int VerifyFailures => (int)WindowTarget.GetProperty("VerifyFailures", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;

    // Dragging a card to the right edge of a board narrower than its lanes scrolls the board sideways under it (12
    // pixels per move): the lanes are visuals of their own that only move, so the frames shift their pixels instead of
    // redrawing the board, none is drawn whole, and every one equals a whole redraw (docs/PERFORMANCE.md).
    [Test]
    public void DragToTheEdge_ScrollsTheLanesByShiftingPixels()
    {
        (KanbanBoard board, List<Job> jobs) = CreateBoard();
        HeadlessWindow window = Host(board, 600, 420);
        bool verify = Verify;
        Verify = true;
        try
        {
            Point card = Local(board, board.GetCardBounds(jobs[0]), 30, 20);
            double edge = PointIn(board, new Point(board.ActualWidth - 12, 0)).X;
            window.MouseMove(card.X, card.Y);
            window.MouseDown(card.X, card.Y);
            for (int i = 1; i <= 6; i++)
            {
                window.MouseMove(card.X + (i * (edge - 40 - card.X) / 6), card.Y + i);
                DoEvents();
            }

            int failures = VerifyFailures;
            long scrolled = RenderStatistics.ScrolledFrames, full = RenderStatistics.FullFrames, frames = RenderStatistics.Frames;
            for (int i = 0; i < 6; i++)
            {
                window.MouseMove(edge - (i % 2), card.Y + 8 + i);
                DoEvents();
            }

            True(RenderStatistics.Frames - frames >= 5, "the drag was shown in frames");
            True(RenderStatistics.ScrolledFrames - scrolled >= 5, $"{RenderStatistics.ScrolledFrames - scrolled} frames shifted the lanes");
            Equal(full, RenderStatistics.FullFrames);
            Equal(failures, VerifyFailures);
            window.MouseUp(edge, card.Y + 14);
            DoEvents();
            Equal("review", jobs[0].Status);
        }
        finally
        {
            Verify = verify;
        }
    }

    [Test]
    public void Snapshots()
    {
        SnapshotThemes("Planning", "KanbanBoard", 1280, 440, CreateGalleryBoard, interact: SchedulerViewTests.Settle);
    }
}
