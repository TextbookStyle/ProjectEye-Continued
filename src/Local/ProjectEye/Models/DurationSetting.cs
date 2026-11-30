using System;

namespace ProjectEye.Models
{
    public sealed class DurationSetting : UINotifyPropertyChanged
    {
        private readonly Action<int> update;
        private readonly Action changed;
        private int value;

        internal DurationSetting(int value, int minimum, int maximum, Action<int> update, Action changed,
            bool usesSeconds = false, bool allowsUnlimited = false, int[] presets = null)
        {
            this.value = value;
            Minimum = minimum;
            Maximum = maximum;
            UsesSeconds = usesSeconds;
            AllowsUnlimited = allowsUnlimited;
            Presets = presets;
            this.update = update;
            this.changed = changed;
        }

        public int Minimum { get; }
        public int Maximum { get; }
        public bool UsesSeconds { get; }
        public bool AllowsUnlimited { get; }
        public int[] Presets { get; }

        public int Value
        {
            get => value;
            set
            {
                if (this.value == value || value < Minimum || value > Maximum) return;
                this.value = value;
                changed();
                OnPropertyChanged(nameof(Value));
            }
        }

        internal void Commit()
        {
            if (Value >= Minimum && Value <= Maximum) update(Value);
        }
    }
}
