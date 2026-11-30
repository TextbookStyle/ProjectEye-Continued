using ProjectEye.Core.Models.Options;
using System;

namespace ProjectEye.Models
{
    public sealed class WorkScheduleSetting : UINotifyPropertyChanged
    {
        private readonly Action changed;
        private bool enabled;
        private WorkDays days;
        private int startMinute;
        private int endMinute;

        internal WorkScheduleSetting(WorkSchedule schedule, Action changed)
        {
            this.changed = changed;
            enabled = schedule.Enabled;
            days = schedule.Days;
            startMinute = schedule.StartMinute;
            endMinute = schedule.EndMinute;
        }

        public bool Enabled
        {
            get => enabled;
            set => SetValue(ref enabled, value, nameof(Enabled));
        }

        public int StartMinute
        {
            get => startMinute;
            set => SetValue(ref startMinute, value, nameof(StartMinute));
        }

        public int EndMinute
        {
            get => endMinute;
            set => SetValue(ref endMinute, value, nameof(EndMinute));
        }

        public bool Monday { get => IsSelected(WorkDays.Monday); set => SetDay(WorkDays.Monday, value, nameof(Monday)); }
        public bool Tuesday { get => IsSelected(WorkDays.Tuesday); set => SetDay(WorkDays.Tuesday, value, nameof(Tuesday)); }
        public bool Wednesday { get => IsSelected(WorkDays.Wednesday); set => SetDay(WorkDays.Wednesday, value, nameof(Wednesday)); }
        public bool Thursday { get => IsSelected(WorkDays.Thursday); set => SetDay(WorkDays.Thursday, value, nameof(Thursday)); }
        public bool Friday { get => IsSelected(WorkDays.Friday); set => SetDay(WorkDays.Friday, value, nameof(Friday)); }
        public bool Saturday { get => IsSelected(WorkDays.Saturday); set => SetDay(WorkDays.Saturday, value, nameof(Saturday)); }
        public bool Sunday { get => IsSelected(WorkDays.Sunday); set => SetDay(WorkDays.Sunday, value, nameof(Sunday)); }

        public bool HasDayError => Enabled && days == WorkDays.None;
        public bool HasTimeError => Enabled && StartMinute == EndMinute;
        public bool HasError => HasDayError || HasTimeError;
        public bool IsOvernight => EndMinute < StartMinute;

        internal WorkSchedule GetSchedule(WorkSchedule previous)
        {
            var schedule = CreateSchedule();
            if (schedule != null) return schedule;
            if (Enabled) return previous;

            // Disabling remains possible even when the draft times or days are invalid.
            return new WorkSchedule
            {
                Days = previous.Days,
                StartMinute = previous.StartMinute,
                EndMinute = previous.EndMinute
            };
        }

        private WorkSchedule CreateSchedule()
        {
            var schedule = new WorkSchedule
            {
                Enabled = Enabled,
                Days = days,
                StartMinute = StartMinute,
                EndMinute = EndMinute
            };
            return schedule.IsValid ? schedule : null;
        }

        private bool IsSelected(WorkDays day) => (days & day) != WorkDays.None;

        private void SetDay(WorkDays day, bool selected, string property) =>
            SetValue(ref days, selected ? days | day : days & ~day, property);

        private void SetValue<T>(ref T field, T value, string property)
        {
            if (Equals(field, value)) return;
            field = value;
            changed();
            OnPropertyChanged(property);
            OnPropertyChanged(nameof(HasDayError));
            OnPropertyChanged(nameof(HasTimeError));
            OnPropertyChanged(nameof(HasError));
            OnPropertyChanged(nameof(IsOvernight));
        }
    }
}
