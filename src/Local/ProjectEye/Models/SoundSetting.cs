using System;

namespace ProjectEye.Models
{
    public sealed class SoundSetting : UINotifyPropertyChanged
    {
        private readonly Func<string> read;
        private readonly Action<string> write;

        internal SoundSetting(Func<string> read, Action<string> write)
        {
            this.read = read;
            this.write = write;
        }

        public string Path
        {
            get { return read() ?? string.Empty; }
            set
            {
                if (Path == value) return;
                write(value);
                OnPropertyChanged(nameof(Path));
                OnPropertyChanged(nameof(FileName));
                OnPropertyChanged(nameof(HasCustomSound));
            }
        }

        public bool HasCustomSound => Path.Length > 0;
        public string FileName
        {
            get
            {
                string path = Path;
                int separator = Math.Max(path.LastIndexOf('/'), path.LastIndexOf('\\'));
                return path.Substring(separator + 1);
            }
        }
    }
}
