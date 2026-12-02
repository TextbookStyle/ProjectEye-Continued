using System;

namespace ProjectEye.Core.Models.Options
{
    [Flags]
    public enum WorkDays
    {
        None = 0,
        Sunday = 1 << (int)DayOfWeek.Sunday,
        Monday = 1 << (int)DayOfWeek.Monday,
        Tuesday = 1 << (int)DayOfWeek.Tuesday,
        Wednesday = 1 << (int)DayOfWeek.Wednesday,
        Thursday = 1 << (int)DayOfWeek.Thursday,
        Friday = 1 << (int)DayOfWeek.Friday,
        Saturday = 1 << (int)DayOfWeek.Saturday
    }

    public class WorkSchedule
    {
        public bool Enabled { get; set; }
        public WorkDays Days { get; set; } = WorkDays.Monday | WorkDays.Tuesday | WorkDays.Wednesday |
            WorkDays.Thursday | WorkDays.Friday;
        public int StartMinute { get; set; } = 9 * 60;
        public int EndMinute { get; set; } = 18 * 60;

        internal bool IsValid =>
            Days != WorkDays.None &&
            StartMinute >= 0 && StartMinute < 24 * 60 &&
            EndMinute >= 0 && EndMinute < 24 * 60 &&
            StartMinute != EndMinute;

        internal DateTime? GetActiveStart(DateTime localTime)
        {
            // The unrestricted schedule has one continuous interval.
            if (!Enabled) return DateTime.MinValue;
            if (!IsValid) return null;

            DateTime day = localTime.Date;
            DateTime start = day.AddMinutes(StartMinute);
            DateTime end = day.AddMinutes(EndMinute);
            if (StartMinute > EndMinute)
            {
                if (localTime < end)
                {
                    day = day.AddDays(-1);
                    start = day.AddMinutes(StartMinute);
                }
                else
                {
                    end = end.AddDays(1);
                }
            }

            return Includes(day.DayOfWeek) && localTime >= start && localTime < end ? (DateTime?)start : null;
        }

        internal DateTime? GetNextStart(DateTime localTime)
        {
            if (!Enabled || !IsValid) return null;

            DateTime candidate = localTime.Date.AddMinutes(StartMinute);
            if (candidate <= localTime) candidate = candidate.AddDays(1);
            for (int offset = 0; offset < 7; offset++)
            {
                DateTime start = candidate.AddDays(offset);
                if (Includes(start.DayOfWeek)) return start;
            }
            return null;
        }

        private bool Includes(DayOfWeek day) => (Days & (WorkDays)(1 << (int)day)) != WorkDays.None;
    }
}
