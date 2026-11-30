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
        private string text;

        internal DurationSetting(int value, int minimum, int maximum, Action<int> update)
        {
            this.minimum = minimum;
            this.maximum = maximum;
            this.update = update;
            text = value.ToString(CultureInfo.InvariantCulture);
        }

        public string Text
        {
            get { return text; }
            set
            {
                if (text == value) return;
                text = value;
                if (TryGetValue(out int duration)) update(duration);
                OnPropertyChanged(nameof(Text));
                OnPropertyChanged(nameof(HasError));
                OnPropertyChanged(nameof(RangeMessage));
            }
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
