using System;

namespace ProjectEye.Models
{
    public sealed class FileSetting : UINotifyPropertyChanged
    {
        private readonly Action<string> update;
        private string path;

        internal FileSetting(string path, Action<string> update = null)
        {
            this.path = path ?? string.Empty;
            this.update = update;
        }

        public string Path
        {
            get { return path; }
            set
            {
                value = value ?? string.Empty;
                if (path == value) return;
                path = value;
                update?.Invoke(value);
                OnPropertyChanged(nameof(Path));
                OnPropertyChanged(nameof(FileName));
                OnPropertyChanged(nameof(HasCustomFile));
            }
        }

        public bool HasCustomFile => Path.Length > 0;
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
