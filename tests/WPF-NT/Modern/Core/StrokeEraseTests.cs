// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows;
using System.Windows.Ink;
using System.Windows.Input;

namespace WpfNt.Modern.Tests;

/// <summary>Erasing a part of a <see cref="Stroke"/>.</summary>
public sealed class StrokeEraseTests : ModernTest
{
    // X, Y and pressure of the points of a stroke drawn with a pen.
    private const string PenPoints =
        "445.3333,456,0.7619 448,456,0.7619 450,455.3333,0.7743 452,455.3333,0.7923 454,455.3333,0.7948 456,455.3333,0.7871 " +
        "458,455.3333,0.7874 460,455.3333,0.7871 462,455.3333,0.7867 464.6667,456,0.7443 466.6667,456,0.7918 468.6667,456.6667,0.7868 " +
        "472,456.6667,0.7044 474,457.3333,0.78 476,457.3333,0.7911 478,458,0.7842 482,458.6667,0.6614 484.6667,459.3333,0.7315 " +
        "486.6667,460,0.7758 488.6667,460,0.7853 492,460.6667,0.6988 496,461.3333,0.6534 500,462,0.6456 503.3333,462,0.6683 " +
        "505.3333,462.6667,0.7514 510,463.3333,0.5926 514,464,0.6212 516,464.6667,0.7479 518,465.3333,0.7547 520.6667,465.3333,0.7244 " +
        "526.6667,466,0.5271 529.3333,467.3333,0.6959 534,468,0.6013 538,468.6667,0.6275 542.6667,469.3333,0.5978 546,470,0.6662 " +
        "552.6667,470.6667,0.5003 555.3333,471.3333,0.6958 562,472,0.4995 567.3333,472.6667,0.5456 573.3333,474,0.5134 580.6667,474.6667,0.4519 " +
        "585.3333,475.3333,0.567 589.3333,476,0.6097 594.6667,476.6667,0.5481 601.3333,477.3333,0.4886 606.6667,478,0.5433 610,478.6667,0.6356 " +
        "616.6667,479.3333,0.4701 622,480,0.5249 628.6667,480,0.4654 636.6667,480.6667,0.3997 642,480.6667,0.5096 647.3333,482,0.507 " +
        "652,482,0.5669 654,482,0.7375 662,482.6667,0.4425 666.6667,482.6667,0.5798 669.3333,482.6667,0.7043 676,482.6667,0.4951 " +
        "680,482.6667,0.6218 684.6667,482.6667,0.5944 689.3333,482.6667,0.5881 694,482.6667,0.5765 696,482.6667,0.7411 700,482.6667,0.6262 " +
        "704,482.6667,0.6229 707.3333,482.6667,0.6665 714.6667,482.6667,0.4531 720.6667,482.6667,0.497 724,482.6667,0.6378 728.6667,482.6667,0.583 " +
        "733.3333,482,0.5853 735.3333,482,0.7535 739.3333,481.3333,0.6395 742,481.3333,0.7221 746,480.6667,0.6479 750,480,0.6395 " +
        "754,478.6667,0.6299 759.3333,478,0.5633 762.6667,477.3333,0.6644 765.3333,476.6667,0.7117 768.6667,476,0.6777 773.3333,474.6667,0.5986 " +
        "777.3333,473.3333,0.6267 781.3333,471.3333,0.61 784.6667,470.6667,0.6539 790.6667,468.6667,0.4977 792.6667,468,0.7275 796,466.6667,0.6488 " +
        "800,465.3333,0.6072 804,463.3333,0.5965 807.3333,462,0.6562 810,460.6667,0.6968 813.3333,458.6667,0.6486 818,456.6667,0.5831 " +
        "820.6667,455.3333,0.6963 822.6667,454,0.74 825.3333,452.6667,0.7093 828.6667,451.3333,0.6766 833.3333,448.6667,0.5741 835.3333,447.3333,0.7345 " +
        "837.3333,446.6667,0.765 840.6667,445.3333,0.675 844.6667,442.6667,0.5888 848.6667,440.6667,0.5973 852,438.6667,0.6245 854,437.3333,0.7189 " +
        "856.6667,436,0.6917 858.6667,434.6667,0.7352 862.6667,432.6667,0.6261 864.6667,431.3333,0.7431 866.6667,430.6667,0.7724 868.6667,429.3333,0.7555 " +
        "871.3333,428.6667,0.7385 875.3333,426.6667,0.6147 877.3333,426,0.7556 880,425.3333,0.7179 882,424.6667,0.7604 884,424,0.7806 " +
        "886,423.3333,0.7829 888,422.6667,0.7864 890,422,0.7879 892,421.3333,0.7883 894,421.3333,0.7963 896,421.3333,0.7973 " +
        "898,420.6667,0.7801 900,420.6667,0.787 902,420.6667,0.7964 904,420,0.7891 906,420,0.7969 908,420,0.8704";

    [Test]
    public void AnEraserThatTouchesTheEdgeOfAStroke_LeavesTheRest()
    {
        // The bottom edge of the eraser runs along the horizontal part of the stroke and touches it where the pressure is highest.
        StrokeCollection rest = Erase(PenStroke(), new Point(684.9383585999957, 446.44199735085795));
        True(rest.Count >= 2, $"{rest.Count} strokes");
        Near(445.33, rest[0].StylusPoints[0].X, 0.1);
        Near(908, rest[^1].StylusPoints[^1].X, 0.1);

        // Between the touched points (669.3, 696 and 707.3) the stroke stays.
        foreach (double x in new[] { 560d, 662d, 684.7, 720d, 850d })
        {
            True(rest.Any(s => s.StylusPoints[0].X <= x && s.StylusPoints[^1].X >= x), $"nothing left at {x}");
        }
    }

    [Test]
    public void AnEraserOverAStroke_SplitsIt()
    {
        StrokeCollection rest = Erase(PenStroke(), new Point(684.9383585999957, 456));
        Equal(2, rest.Count);
        Near(658.8, rest[0].StylusPoints[^1].X, 0.2);
        Near(711, rest[1].StylusPoints[0].X, 0.2);
    }

    [Test]
    public void AnEraserBesideAStroke_LeavesIt()
        => True(Erase(PenStroke(), new Point(684.9383585999957, 442)) == null);

    private static Stroke PenStroke()
    {
        var points = new StylusPointCollection();
        foreach (string point in PenPoints.Split(' '))
        {
            double[] v = point.Split(',').Select(p => double.Parse(p, CultureInfo.InvariantCulture)).ToArray();
            points.Add(new StylusPoint(v[0], v[1], (float)v[2]));
        }
        return new Stroke(points);
    }

    private static StrokeCollection Erase(Stroke stroke, Point center)
    {
        StrokeCollection rest = null;
        IncrementalStrokeHitTester tester = new StrokeCollection { stroke }.GetIncrementalStrokeHitTester(new RectangleStylusShape(50, 70));
        tester.StrokeHit += (_, e) => rest = e.GetPointEraseResults();
        tester.AddPoint(center);
        tester.EndHitTesting();
        return rest;
    }
}
