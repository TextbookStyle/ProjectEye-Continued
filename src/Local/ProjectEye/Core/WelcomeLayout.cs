using System;

namespace ProjectEye.Core
{
    internal sealed class WelcomeLayout
    {
        internal WelcomeLayout(double width, double height)
        {
            Spacious = width >= 820 && height >= 600;
            Padding = width < 420 ? 16 : Spacious ? 32 : 24;
            ColumnWidth = Spacious ? 880 : 680;
            ColumnHeight = Spacious ? Math.Min(height - 24, 700) : double.PositiveInfinity;
            HeadingSize = Spacious ? 36 : 28;
            BodySize = Spacious ? 18 : 16;
            DetailSize = Spacious ? 16 : 14;
            PreviewHeight = Math.Max(128, Math.Min(height * 0.44, Spacious ? 350 : 220));
        }

        internal bool Spacious { get; }
        internal double Padding { get; }
        internal double ColumnWidth { get; }
        internal double ColumnHeight { get; }
        internal double HeadingSize { get; }
        internal double BodySize { get; }
        internal double DetailSize { get; }
        internal double PreviewHeight { get; }
    }
}
