using System;

namespace ProjectEye.Core.Models.Statistic
{
    public enum EyeSegmentKind
    {
        Screen,
        Rest,
        CompletedRest,
        InterruptedRest
    }

    public sealed class EyeSegmentModel
    {
        public int ID { get; set; }
        public string SegmentKey { get; set; }
        public DateTime StartUtc { get; set; }
        public DateTime EndUtc { get; set; }
        public EyeSegmentKind Kind { get; set; }
    }
}
