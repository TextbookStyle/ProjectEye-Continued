using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;

namespace ProjectEye.Core.Net
{
    public class GithubRelease
    {
        public class VersionInfo
        {
            /// <summary>
            /// 版本标题
            /// </summary>
            public string Title { get; set; }
            /// <summary>
            /// 版本号
            /// </summary>
            public string Version { get; set; }
            /// <summary>
            /// 是否是预览版本
            /// </summary>
            public bool IsPre { get; set; }
            /// <summary>
            /// 下载路径
            /// </summary>
            public string DownloadUrl { get; set; }
            /// <summary>
            /// 版本更新内容网页链接
            /// </summary>
            public string HtmlUrl { get; set; }
        }
        public class GithubModel
        {
            public string tag_name { get; set; }
            public string html_url { get; set; }
            public string name { get; set; }
            public bool prerelease { get; set; }

            public List<GithubAssetsModel> assets { get; set; }
        }
        public class GithubAssetsModel
        {
            public string browser_download_url { get; set; }
        }
        private string githubUrl;
        private string nowVersion;
        public VersionInfo Info { get; set; }

        public event UpdaterEventHandler RequestCompleteEvent;
        public event UpdaterEventHandler RequestErrorEvent;
        public delegate void UpdaterEventHandler(object sender, object value);
        public GithubRelease(string githubUrl, string nowVersion)
        {
            this.githubUrl = githubUrl;
            this.nowVersion = nowVersion;
            Info = new VersionInfo();
        }
        public bool IsCanUpdate()
        {
            return !string.IsNullOrEmpty(Info.DownloadUrl) &&
                TryParseRelease(nowVersion, out var current, out var currentStage) &&
                TryParseRelease(Info.Version, out var latest, out var latestStage) &&
                (latest > current || (latest == current && latestStage > currentStage));
        }

        private static bool TryParseRelease(string text, out Version version, out int stage)
        {
            var parts = (text ?? "").Trim().TrimStart('v', 'V').Split(new[] { '-' }, 2);
            stage = 3;
            if (parts.Length == 2)
            {
                switch (parts[1])
                {
                    case "dev": stage = 0; break;
                    case "alpha": stage = 1; break;
                    case "beta": stage = 2; break;
                    default: stage = -1; break;
                }
            }
            return Version.TryParse(parts[0], out version) && stage >= 0;
        }

        public void GetRequest()
        {
            new Thread(requestThread).Start();
        }

        private void requestThread()
        {
            try
            {
                System.Net.ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                HttpWebRequest httpWebRequest = WebRequest.Create(githubUrl) as HttpWebRequest;
                httpWebRequest.Timeout = 60 * 1000;
                httpWebRequest.ReadWriteTimeout = 60000;
                httpWebRequest.AllowAutoRedirect = true;
                httpWebRequest.UserAgent = "Mozilla/5.0 (Windows NT 10.0; WOW64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/68.0.3440.106 Safari/537.36";
                using (var response = (HttpWebResponse)httpWebRequest.GetResponse())
                using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
                {
                    var data = JsonConvert.DeserializeObject<GithubModel>(reader.ReadToEnd());
                    Info.IsPre = data.prerelease;
                    Info.Title = data.name;
                    Info.Version = data.tag_name;
                    Info.DownloadUrl = data.assets?.Find(asset =>
                        asset?.browser_download_url?.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) == true)?.browser_download_url;
                    Info.HtmlUrl = data.html_url;
                    RequestCompleteEvent?.Invoke(this, Info);
                }

            }
            catch (WebException error) when ((error.Response as HttpWebResponse)?.StatusCode == HttpStatusCode.NotFound)
            {
                error.Response.Close();
                RequestCompleteEvent?.Invoke(this, Info);
            }
            catch (Exception ec)
            {
                LogHelper.Warning(ec.ToString());
                RequestErrorEvent?.Invoke(this, ec.Message);
            }
        }
    }
}
