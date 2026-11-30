using System;
using System.Globalization;
using System.Windows;

namespace ProjectEye.Models
{
    public sealed class DurationSetting : UINotifyPropertyChanged
    {
        private readonly int minimum;
        private readonly int maximum;
        private readonly Action<int> update;
        private readonly Action changed;
        private string text;

        internal DurationSetting(int value, int minimum, int maximum, Action<int> update, Action changed)
        {
            this.minimum = minimum;
            this.maximum = maximum;
            this.update = update;
            this.changed = changed;
            text = value.ToString(CultureInfo.InvariantCulture);
        }

        public string Text
        {
            get { return text; }
            set
            {
                if (text == value) return;
                text = value;
                changed();
                OnPropertyChanged(nameof(Text));
                OnPropertyChanged(nameof(HasError));
                OnPropertyChanged(nameof(RangeMessage));
            }
        }

        internal void Commit()
        {
            if (TryGetValue(out int duration)) update(duration);
        }

        public bool HasError => !TryGetValue(out _);

        public string RangeMessage => string.Format((string)Application.Current.Resources["Lang_SettingsDurationRange"], minimum, maximum);

        private bool TryGetValue(out int value)
        {
            return int.TryParse(text?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out value)
                && value >= minimum && value <= maximum;
        }
    }
}
