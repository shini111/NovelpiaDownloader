using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace NovelpiaDownloader
{
    public partial class MainWin : Form
    {
        public MainWin()
        {
            InitializeComponent();
            novelpia = new Novelpia();
            this.SizeChanged += (s, e) => Lang.Relayout(this);

            BonusNeverCheck.CheckedChanged += (s, e) => { if (BonusNeverCheck.Checked && BonusAlwaysCheck.Checked) BonusAlwaysCheck.Checked = false; };
            BonusAlwaysCheck.CheckedChanged += (s, e) => { if (BonusAlwaysCheck.Checked && BonusNeverCheck.Checked) BonusNeverCheck.Checked = false; };

            string lang = Lang.En;
            if (File.Exists("config.json"))
            {
                var config_dict = new JavaScriptSerializer().Deserialize<Dictionary<string, dynamic>>(File.ReadAllText("config.json"));
                if (config_dict.ContainsKey("language"))
                    lang = config_dict["language"];
                ApplyLanguage(lang);
                if (config_dict.ContainsKey("thread_num"))
                    ThreadNum.Value = config_dict["thread_num"];
                if (config_dict.ContainsKey("interval_num"))
                    IntervalNum.Value = config_dict["interval_num"];
                if (config_dict.ContainsKey("mapping_path"))
                    font_mapping = new FontMapping(FontBox.Text = config_dict["mapping_path"]);
                if (config_dict.ContainsKey("output_dir"))
                    OutputDirText.Text = config_dict["output_dir"];
                if (config_dict.ContainsKey("include_notice"))
                    NoticeCheck.Checked = config_dict["include_notice"];
                if (config_dict.ContainsKey("remove_blank"))
                    RemoveBlankCheck.Checked = config_dict["remove_blank"];
                if (config_dict.ContainsKey("keep_html"))
                    KeepHtmlCheck.Checked = config_dict["keep_html"];
                if (config_dict.ContainsKey("retry_num"))
                    RetryNum.Value = config_dict["retry_num"];
                if (config_dict.ContainsKey("compress"))
                    CompressCheck.Checked = config_dict["compress"];
                if (config_dict.ContainsKey("download_image"))
                    DownloadImageCheck.Checked = config_dict["download_image"];
                if (config_dict.ContainsKey("stop_on_error"))
                    StopOnErrorCheck.Checked = config_dict["stop_on_error"];
                if (config_dict.ContainsKey("include_novel_no"))
                    IncludeNovelNoCheck.Checked = config_dict["include_novel_no"];
                if (config_dict.ContainsKey("include_chapter_range"))
                    IncludeChapterRangeCheck.Checked = config_dict["include_chapter_range"];
                if (config_dict.ContainsKey("vertical"))
                    VerticalCheck.Checked = config_dict["vertical"];
                if (config_dict.ContainsKey("gothic"))
                    GothicCheck.Checked = config_dict["gothic"];
                if (config_dict.ContainsKey("bonus_never"))
                    BonusNeverCheck.Checked = config_dict["bonus_never"];
                if (config_dict.ContainsKey("bonus_always"))
                    BonusAlwaysCheck.Checked = config_dict["bonus_always"];
                if (config_dict.ContainsKey("chapter_plus_one"))
                    ChapterPlusOneCheck.Checked = config_dict["chapter_plus_one"];
                if (config_dict.ContainsKey("new_numbering"))
                    NewNumberingCheck.Checked = config_dict["new_numbering"];
                // Email login only when an email is saved; with empty fields the saved LOGINKEY is used.
                if (config_dict.ContainsKey("email") && config_dict.ContainsKey("wd") && !string.IsNullOrEmpty(config_dict["email"] as string))
                    if (novelpia.Login(EmailText.Text = config_dict["email"], PasswordText.Text = config_dict["wd"]))
                    {
                        ConsoleBox.AppendText(Lang.T("login_ok"));
                        FileLog(Lang.T("login_ok"));
                        LoginkeyText.Text = novelpia.loginkey;
                        return;
                    }
                    else
                    {
                        ConsoleBox.AppendText(Lang.T("login_fail"));
                        FileLog(Lang.T("login_fail"));
                    }
                if (config_dict.ContainsKey("loginkey"))
                {
                    novelpia.loginkey = LoginkeyText.Text = config_dict["loginkey"];
                    string keyMsg = "Saved LOGINKEY loaded (" + novelpia.loginkey.Length + " chars).\r\n";
                    ConsoleBox.AppendText(keyMsg);
                    FileLog(keyMsg);
                }
            }
            else
                ApplyLanguage(lang);
        }

        void ApplyLanguage(string lang)
        {
            int idx = System.Array.IndexOf(Lang.Codes, lang);
            if (idx < 0)
            {
                lang = Lang.En;
                idx = System.Array.IndexOf(Lang.Codes, lang);
            }
            LanguageBox.SelectedIndex = idx;
            Lang.Apply(this, lang);
        }

        private void LanguageBox_SelectedIndexChanged(object sender, EventArgs e)
        {
            int idx = LanguageBox.SelectedIndex;
            if (idx < 0 || idx >= Lang.Codes.Length) idx = 0;
            Lang.Apply(this, Lang.Codes[idx]);
        }

        readonly Novelpia novelpia;
        private FontMapping font_mapping;
        private volatile bool _running;
        private volatile bool _cancelRequested;
        private readonly List<DownloadJob> _queue = new List<DownloadJob>();
        private bool _queueRunning;

        private class DownloadJob
        {
            public string novelNo;
            public string title;
            public bool saveAsEpub, includeNotice, removeBlank, keepHtml, compress, downloadImage, stopOnError;
            public bool includeNovelNoInName, includeChapterRangeInName;
            public bool vertical, gothic;
            public bool bonusNever, bonusAlways;
            public bool chapterPlusOne; // adds 1 to the chapter number in saved file names only
            public bool newNumbering;   // true = newer upstream file numbering and From/To; false (default) = old downloader style
            public bool fromChecked, toChecked;
            public int fromN, toN;
            public int retry, threadNum;
            public float interval;
            public string outputDir;
            public string targetPath;
        }
        private int _progress_total;
        private int _progress_done;
        private int _progress_fail;
        private int _progress_skip;
        private int _lastLineStart = -1;
        private long _lastProgressTicks;

        private void DownloadButton_Click(object sender, EventArgs e)
        {
            if (_running)
            {
                _cancelRequested = true;
                DownloadButton.Enabled = false;
                DownloadButton.Text = Lang.T("btn_stopping");
                return;
            }
            var job = BuildJobFromUI();
            if (job == null) return;
            if (!ResolveTargetPath(job, askIfMissing: true)) return;
            StartSingleJob(job, onAllDone: null);
        }

        private DownloadJob BuildJobFromUI(string overrideNovelNo = null)
        {
            string novelNo = overrideNovelNo;
            if (novelNo == null)
            {
                var noMatch = Regex.Match(NovelNoText.Text ?? "", @"\d+");
                if (!noMatch.Success) return null;
                novelNo = noMatch.Value;
            }
            var job = new DownloadJob
            {
                novelNo = novelNo,
                saveAsEpub = EpubButton.Checked,
                includeNotice = NoticeCheck.Checked,
                removeBlank = RemoveBlankCheck.Checked,
                keepHtml = KeepHtmlCheck.Checked,
                compress = CompressCheck.Checked,
                downloadImage = DownloadImageCheck.Checked,
                stopOnError = StopOnErrorCheck.Checked,
                includeNovelNoInName = IncludeNovelNoCheck.Checked,
                includeChapterRangeInName = IncludeChapterRangeCheck.Checked,
                vertical = VerticalCheck.Checked,
                gothic = GothicCheck.Checked,
                bonusNever = BonusNeverCheck.Checked,
                bonusAlways = BonusAlwaysCheck.Checked,
                newNumbering = NewNumberingCheck.Checked,
                chapterPlusOne = ChapterPlusOneCheck.Checked,
                fromChecked = FromCheck.Checked,
                toChecked = ToCheck.Checked,
                fromN = (int)FromNum.Value,
                toN = (int)ToNum.Value,
                retry = (int)RetryNum.Value,
                threadNum = (int)ThreadNum.Value,
                interval = (float)IntervalNum.Value,
                outputDir = OutputDirText.Text.Trim(),
            };
            return job;
        }

        // Queue / batch (askIfMissing false): saved in the Save to folder, named after the novel ID.
        // Single download (askIfMissing true): always asks, so you pick the name yourself.
        private bool ResolveTargetPath(DownloadJob job, bool askIfMissing)
        {
            string ext = job.saveAsEpub ? ".epub" : ".txt";
            bool folderOk = !string.IsNullOrEmpty(job.outputDir) && Directory.Exists(job.outputDir);
            if (!askIfMissing)
            {
                if (!folderOk) return false;
                string name = job.novelNo;
                if (job.includeChapterRangeInName && (job.fromChecked || job.toChecked))
                {
                    int fromN = job.fromChecked ? job.fromN : 1;
                    string toN = job.toChecked ? job.toN.ToString() : "end";
                    name = $"{name}_{fromN}-{toN}";
                }
                if (string.IsNullOrEmpty(job.title)) job.title = job.novelNo;
                job.targetPath = Path.Combine(job.outputDir, name + ext);
                return true;
            }
            string targetPath = null;
            using (var sfd = new SaveFileDialog
            {
                Filter = job.saveAsEpub ? "|*.epub" : "|*.txt",
                DefaultExt = ext.TrimStart('.'),
                AddExtension = true,
                FileName = job.novelNo
            })
            {
                if (folderOk) sfd.InitialDirectory = job.outputDir;
                if (sfd.ShowDialog() == DialogResult.OK)
                    targetPath = sfd.FileName;
            }
            if (targetPath == null) return false;
            job.targetPath = targetPath;
            if (string.IsNullOrEmpty(job.title))
                job.title = Path.GetFileNameWithoutExtension(targetPath);
            return true;
        }

        private void StartSingleJob(DownloadJob job, Action onAllDone)
        {
            _running = true;
            _cancelRequested = false;
            DownloadButton.Text = Lang.T("btn_stop");
            Download(job, onAllDone);
        }

        private void OutputDirButton_Click(object sender, EventArgs e)
        {
            FolderBrowserDialog fbd = new FolderBrowserDialog
            {
                Description = Lang.T("folder_select"),
                SelectedPath = OutputDirText.Text
            };
            if (fbd.ShowDialog() == DialogResult.OK)
                OutputDirText.Text = fbd.SelectedPath;
            fbd.Dispose();
        }

        // Adds the novel in the Novel ID box to the queue. If that box holds the path of a
        // list file instead, the whole file is imported (same as the Import list button).
        private void AddToListButton_Click(object sender, EventArgs e)
        {
            string raw = (NovelNoText.Text ?? "").Trim().Trim('"');
            if (raw.Length > 0 && File.Exists(raw))
            {
                ImportListFile(raw);
                return;
            }
            var job = BuildJobFromUI();
            if (job == null) return;
            AddJobToQueue(job);
        }

        private void ImportListButton_Click(object sender, EventArgs e)
        {
            using (var ofd = new OpenFileDialog { Filter = "Text files (*.txt;*.csv)|*.txt;*.csv|All files (*.*)|*.*" })
            {
                if (ofd.ShowDialog() == DialogResult.OK)
                    ImportListFile(ofd.FileName);
            }
        }

        // One novel per line. Accepted: "434563", a novelpia URL, or "name,434563".
        // Blank lines and lines starting with # are ignored.
        private static string ParseListLine(string line)
        {
            if (line == null) return null;
            line = line.Trim();
            if (line.Length == 0 || line.StartsWith("#")) return null;
            int sep = line.LastIndexOfAny(new[] { ',', '\t' });
            string part = sep >= 0 ? line.Substring(sep + 1) : line;
            var m = Regex.Match(part, @"\d+");
            return m.Success ? m.Value : null;
        }

        private void SetImportBusy(bool busy)
        {
            ImportListButton.Enabled = !busy;
            AddToListButton.Enabled = !busy;
            QueueDownloadButton.Enabled = !busy;
            QueueDeleteAllButton.Enabled = !busy;
            QueueDeleteSelectedButton.Enabled = !busy;
        }

        // Queues every novel in the file with the settings currently shown in the window.
        // Titles are fetched in the background, a second or so apart, so the window stays usable.
        private void ImportListFile(string path)
        {
            if (_running || _queueRunning)
            {
                Log("Wait for the current download to finish before importing a list.\r\n");
                return;
            }
            string[] lines;
            try { lines = File.ReadAllLines(path); }
            catch (Exception ex)
            {
                Log("Could not read the list: " + ex.Message + "\r\n");
                return;
            }
            var jobs = new List<DownloadJob>();
            int dups = 0;
            foreach (string line in lines)
            {
                string id = ParseListLine(line);
                if (id == null) continue;
                var job = BuildJobFromUI(id);
                if (job == null) continue;
                if (IsDuplicateJob(job) || IsDuplicateJob(job, jobs)) { dups++; continue; }
                jobs.Add(job);
            }
            string fileName = Path.GetFileName(path);
            if (jobs.Count == 0)
            {
                Log("No new novel numbers found in " + fileName + (dups > 0 ? " (" + dups + " already queued)" : "") + ".\r\n");
                return;
            }
            SetImportBusy(true);
            Log("Importing " + jobs.Count + " novel(s) from " + fileName + "...\r\n");
            Task.Run(() =>
            {
                int added = 0;
                try
                {
                    foreach (var job in jobs)
                    {
                        string fetched = FetchNovelTitle(job.novelNo);
                        job.title = string.IsNullOrEmpty(fetched) ? job.novelNo : fetched;
                        Invoke(new Action(() =>
                        {
                            _queue.Add(job);
                            DownloadList.Items.Add(FormatJobLabel(job));
                        }));
                        added++;
                        Thread.Sleep((int)RandRange(800, 1800));
                    }
                }
                finally
                {
                    Invoke(new Action(() =>
                    {
                        Log("Imported " + added + " novel(s)" + (dups > 0 ? ", skipped " + dups + " duplicate(s)" : "") + ".\r\n");
                        SetImportBusy(false);
                    }));
                }
            });
        }

        private bool IsDuplicateJob(DownloadJob job, List<DownloadJob> list = null)
        {
            foreach (var existing in list ?? _queue)
            {
                if (existing.novelNo == job.novelNo &&
                    existing.fromChecked == job.fromChecked && existing.toChecked == job.toChecked &&
                    existing.fromN == job.fromN && existing.toN == job.toN &&
                    existing.saveAsEpub == job.saveAsEpub &&
                    existing.vertical == job.vertical && existing.gothic == job.gothic &&
                    existing.bonusNever == job.bonusNever && existing.bonusAlways == job.bonusAlways &&
                    existing.newNumbering == job.newNumbering &&
                    existing.chapterPlusOne == job.chapterPlusOne)
                    return true;
            }
            return false;
        }

        private bool AddJobToQueue(DownloadJob job)
        {
            if (IsDuplicateJob(job))
            {
                Log(Lang.T("queue_dup", FormatJobLabel(job)));
                return false;
            }
            if (string.IsNullOrEmpty(job.title))
            {
                string fetched = FetchNovelTitle(job.novelNo);
                job.title = string.IsNullOrEmpty(fetched) ? job.novelNo : fetched;
            }
            _queue.Add(job);
            DownloadList.Items.Add(FormatJobLabel(job));
            Log(Lang.T("queue_added", FormatJobLabel(job)));
            return true;
        }

        private static string FormatJobLabel(DownloadJob job)
        {
            string range;
            if (job.fromChecked || job.toChecked)
            {
                string a = job.fromChecked ? job.fromN.ToString() : "1";
                string b = job.toChecked ? job.toN.ToString() : "end";
                range = $"  ({a}-{b})";
            }
            else range = "";
            string ext = job.saveAsEpub ? "epub" : "txt";
            string title = string.IsNullOrEmpty(job.title) ? job.novelNo : job.title;
            return $"[{job.novelNo}] {title}{range}  ·  {ext}";
        }

        private void QueueDeleteAllButton_Click(object sender, EventArgs e)
        {
            if (_queueRunning || _running) return;
            _queue.Clear();
            DownloadList.Items.Clear();
        }

        private void QueueDeleteSelectedButton_Click(object sender, EventArgs e)
        {
            if (_queueRunning || _running) return;
            var indices = new List<int>();
            foreach (int idx in DownloadList.SelectedIndices) indices.Add(idx);
            indices.Sort();
            for (int i = indices.Count - 1; i >= 0; i--)
            {
                int k = indices[i];
                if (k < 0 || k >= _queue.Count) continue;
                _queue.RemoveAt(k);
                DownloadList.Items.RemoveAt(k);
            }
        }

        private void QueueDownloadButton_Click(object sender, EventArgs e)
        {
            if (_running || _queueRunning) return;
            if (_queue.Count == 0) return;
            _queueRunning = true;
            QueueDownloadButton.Enabled = false;
            QueueDeleteAllButton.Enabled = false;
            QueueDeleteSelectedButton.Enabled = false;
            AddToListButton.Enabled = false;
            var snapshot = new List<DownloadJob>(_queue);
            Log(Lang.T("queue_start", snapshot.Count));
            RunQueueChain(snapshot, 0);
        }

        private void RunQueueChain(List<DownloadJob> jobs, int index)
        {
            if (index >= jobs.Count || _cancelRequested)
            {
                FinishQueue();
                return;
            }
            var job = jobs[index];
            if (!ResolveTargetPath(job, askIfMissing: false))
            {
                Log(Lang.T("queue_skip", FormatJobLabel(job)));
                RunQueueChain(jobs, index + 1);
                return;
            }
            Log(Lang.T("queue_book_header", index + 1, jobs.Count, FormatJobLabel(job)) + "\r\n");
            StartSingleJob(job, onAllDone: () => RunQueueChainAfterPause(jobs, index + 1));
        }

        // Random pause between novels. A WinForms timer is used because onAllDone runs on
        // the UI thread, so sleeping here would freeze the window.
        private void RunQueueChainAfterPause(List<DownloadJob> jobs, int index)
        {
            if (index >= jobs.Count || _cancelRequested)
            {
                RunQueueChain(jobs, index);
                return;
            }
            int secs = (int)RandRange(QueuePauseMinSec, QueuePauseMaxSec + 1);
            Log("Waiting " + secs + "s before the next novel...\r\n");
            var timer = new System.Windows.Forms.Timer { Interval = secs * 1000 };
            timer.Tick += (s, e) =>
            {
                timer.Stop();
                timer.Dispose();
                RunQueueChain(jobs, index);
            };
            timer.Start();
        }

        private void FinishQueue()
        {
            _queueRunning = false;
            QueueDownloadButton.Enabled = true;
            QueueDeleteAllButton.Enabled = true;
            QueueDeleteSelectedButton.Enabled = true;
            AddToListButton.Enabled = true;
            Log(Lang.T("queue_done"));
        }

        private string FetchNovelTitle(string novelNo)
        {
            try
            {
                string html = GetRequest($"https://novelpia.com/novel/{novelNo}", novelpia.loginkey);
                var m = Regex.Match(html, @"productName = '(.+?)';");
                return m.Success ? HttpUtility.HtmlDecode(m.Groups[1].Value) : null;
            }
            catch
            {
                return null;
            }
        }

        void Download(DownloadJob job, Action onAllDone)
        {
            string novelNo = job.novelNo;
            bool saveAsEpub = job.saveAsEpub;
            bool includeNotice = job.includeNotice;
            bool removeBlank = job.removeBlank;
            bool keepHtml = job.keepHtml;
            bool compress = job.compress;
            bool downloadImage = job.downloadImage;
            bool vertical = job.vertical;
            bool gothic = job.gothic;
            bool bonusNever = job.bonusNever;
            bool bonusAlways = job.bonusAlways;
            int retry = job.retry;
            string path = job.targetPath;
            _logNovel = novelNo;
            FileLog("=== START novel " + novelNo + " '" + job.title + "' format=" + (saveAsEpub ? "epub" : "txt")
                + " range=" + (job.fromChecked ? job.fromN.ToString() : "1") + "-" + (job.toChecked ? job.toN.ToString() : "end")
                + " keepHtml=" + keepHtml + " threads=" + job.threadNum + " interval=" + job.interval + " -> " + path);
            Log("  Cookies sent: " + DescribeCookies() + "\r\n");
            EnableAdultMode();
            Log(Lang.T("sep") + Lang.T("download_start"));
            string directory = Path.Combine(Path.GetDirectoryName(path), novelNo);
            Directory.CreateDirectory(directory);
            int thread_num = job.threadNum;
            float interval = job.interval;
            // Ranges work like the old downloader: From/To are positions in the novel's chapter
            // list, counted from 1 and inclusive (From 25 To 30 = the 25th to the 30th chapter).
            bool newNumbering = job.newNumbering;
            // "+1 to chapter" only shifts the number written in the file name; ranges are untouched.
            int fileNoOffset = job.chapterPlusOne ? 1 : 0;
            // Default (old downloader): From/To are chapter positions, From is 1-based and To inclusive.
            // "Newer numbering" ticked: From/To are EP numbers as in the upstream version.
            int from = newNumbering ? (job.fromChecked ? job.fromN : 0) : (job.fromChecked ? Math.Max(job.fromN - 1, 0) : 0);
            int to = job.toChecked ? job.toN : int.MaxValue;
            _stopOnError = job.stopOnError;
            _retryCount = retry;
            _hadFatalError = false;
            _novelGaveUp = false;
            Task.Run(() =>
            {
                try
                {
                    string novelPageHtml = (saveAsEpub || includeNotice) ? GetRequest($"https://novelpia.com/novel/{novelNo}", novelpia.loginkey) : null;
                    int page = 0;
                    var seenChapterIds = new HashSet<string>();
                    var chapterNames = new List<(string, string)>();
                    var chapterHtmls = new ConcurrentDictionary<string, string>();
                    var images = new ImageContext();
                    List<Thread> threads = new List<Thread>();
                    if (includeNotice && novelPageHtml != null)
                    {
                        var notice_table = Regex.Match(novelPageHtml, @"<table[^>]*class=""[^""]*notice_table[^""]*""[^>]*>(.+?)</table>", RegexOptions.Singleline);
                        if (notice_table.Success)
                        {
                            var notices = Regex.Matches(notice_table.Groups[1].Value, @"location='/viewer/(\d+)';""[^>]*><b>(.+?)</b>", RegexOptions.Singleline);
                            int noticeNo = 1;
                            foreach (Match notice in notices)
                            {
                                string chapterId = notice.Groups[1].Value;
                                string chapterName = notice.Groups[2].Value;
                                string jsonPath = Path.Combine(directory, $"notice_{noticeNo.ToString().PadLeft(4, '0')}.json");
                                string capturedName = chapterName;
                                string capturedId = chapterId;
                                string capturedPath = jsonPath;
                                string encodedName = HttpUtility.HtmlEncode($"[{Lang.T("notice")}] {chapterName}");
                                threads.Add(new Thread(() =>
                                {
                                    DownloadChapter(capturedId, capturedName, capturedPath, "");
                                    if (saveAsEpub && File.Exists(capturedPath))
                                    {
                                        string html = BuildChapterHtml(encodedName, capturedPath, keepHtml, removeBlank, downloadImage, images);
                                        if (html != null)
                                            chapterHtmls[capturedPath] = html;
                                    }
                                }));
                                chapterNames.Add((encodedName, capturedPath));
                                noticeNo++;
                            }
                        }
                    }
                    bool get_content = true;
                    // Two passes: first paginate to collect every chapter's metadata
                    // (and the final EP number), then filter and queue downloads. Only a
                    // BONUS that sits after the last real EP gets a virtual "post-final-EP"
                    // number; a mid-story BONUS rides on the preceding EP's range membership
                    // and does not consume an EP slot.
                    var allChapters = new List<(string kind, string chapterId, string chapterName, int epNo)>();
                    int maxEpFinal = 0;
                    Log(Lang.T("fetching_chapters") + "\r\n");
                    int chaptersFoundLogStart = -1;
                    if (InvokeRequired)
                        Invoke(new Action(() => { chaptersFoundLogStart = ConsoleBox.TextLength; ConsoleBox.AppendText(Lang.T("chapter_list_progress", 0)); ConsoleBox.SelectionStart = ConsoleBox.TextLength; ConsoleBox.ScrollToCaret(); }));
                    else
                    { chaptersFoundLogStart = ConsoleBox.TextLength; ConsoleBox.AppendText(Lang.T("chapter_list_progress", 0)); ConsoleBox.SelectionStart = ConsoleBox.TextLength; ConsoleBox.ScrollToCaret(); }
                    while (get_content)
                    {
                        if (_cancelRequested) break;
                        string data = $"novel_no={novelNo}&sort=DOWN&page={page}";
                        string resp = PostRequest("https://novelpia.com/proc/episode_list", novelpia.loginkey, data, "https://novelpia.com/");
                        var chapters = Regex.Matches(resp, @"id=""bookmark_(\d+)""></i>(.+?)</b>.+?>(EP\.(\d+)|BONUS)<", RegexOptions.Singleline);
                        if (chapters.Count == 0)
                            break;
                        if (seenChapterIds.Contains(chapters[0].Groups[1].Value))
                            break;
                        foreach (Match chapter in chapters)
                        {
                            string kind = chapter.Groups[3].Value;
                            bool isBonus = kind == "BONUS";
                            string chapterId = chapter.Groups[1].Value;
                            if (!seenChapterIds.Add(chapterId))
                                continue;
                            int epNo = isBonus ? 0 : int.Parse(chapter.Groups[4].Value);
                            if (!isBonus && epNo > maxEpFinal)
                                maxEpFinal = epNo;
                            allChapters.Add((kind, chapterId, chapter.Groups[2].Value, epNo));
                            // Stop paginating once we pass the EP cap, unless "always
                            // include BONUS" still needs to sweep the trailing BONUS.
                            if ((newNumbering ? (!isBonus && epNo > to) : (allChapters.Count >= to)) && !bonusAlways)
                            {
                                get_content = false;
                                break;
                            }
                        }
                        // refresh "chapter list progress" line
                        int foundCnt = allChapters.Count;
                        int capturedStart = chaptersFoundLogStart;
                        BeginInvoke(new Action(() =>
                        {
                            int len = ConsoleBox.TextLength - capturedStart;
                            ConsoleBox.Select(capturedStart, len);
                            ConsoleBox.SelectedText = Lang.T("chapter_list_progress", foundCnt);
                            ConsoleBox.SelectionStart = ConsoleBox.TextLength;
                            ConsoleBox.ScrollToCaret();
                        }));
                        if (!get_content)
                            break;
                        page++;
                    }
                    // finalize chapter list line
                    {
                        int foundCnt = allChapters.Count;
                        int capturedStart = chaptersFoundLogStart;
                        FileLog(Lang.T("chapter_list_done", foundCnt));
                        if (InvokeRequired)
                            Invoke(new Action(() => { int len = ConsoleBox.TextLength - capturedStart; ConsoleBox.Select(capturedStart, len); ConsoleBox.SelectedText = Lang.T("chapter_list_done", foundCnt) + "\r\n"; ConsoleBox.SelectionStart = ConsoleBox.TextLength; ConsoleBox.ScrollToCaret(); }));
                        else
                        { int len = ConsoleBox.TextLength - capturedStart; ConsoleBox.Select(capturedStart, len); ConsoleBox.SelectedText = Lang.T("chapter_list_done", foundCnt) + "\r\n"; ConsoleBox.SelectionStart = ConsoleBox.TextLength; ConsoleBox.ScrollToCaret(); }
                    }
                    // Second pass: apply from/to filtering and queue download threads.
                    // File numbers follow the old downloader: the 0-based position of the chapter in
                    // the novel's full list (BONUS included), so the first chapter is chapter0000
                    // and a range never renumbers anything (starting at the 25th chapter gives
                    // chapter0024 onwards).
                    int listPos = -1;
                    int bonusIdx = 0, bonusTailIdx = 0, runningMaxEp = 0, lastEpNo = 0;
                    foreach (var ch in allChapters)
                    {
                        listPos++;
                        bool isBonus = ch.kind == "BONUS";
                        string jsonPath, label;
                        if (!newNumbering)
                        {
                            if (isBonus && bonusNever)
                                continue;
                            // "Always include BONUS" ignores the range for BONUS chapters only.
                            if (!(isBonus && bonusAlways))
                            {
                                if (listPos < from)
                                    continue;
                                if (listPos >= to)
                                    continue;
                            }
                            jsonPath = Path.Combine(directory, $"{(listPos + fileNoOffset).ToString().PadLeft(4, '0')}.json");
                            label = isBonus ? "BONUS" : $"EP.{ch.epNo:D4}";
                        }
                        else if (isBonus)
                        {
                            // Newer upstream behaviour: bonus_NNNN files, ranges counted in EP numbers.
                            bonusIdx++;
                            if (bonusNever)
                                continue;
                            if (!bonusAlways)
                            {
                                bool isTail = maxEpFinal > 0 && runningMaxEp >= maxEpFinal;
                                if (isTail)
                                {
                                    int virtualNo = maxEpFinal + (++bonusTailIdx);
                                    if (virtualNo < from)
                                        continue;
                                    if (virtualNo > to)
                                        break;
                                }
                                else
                                {
                                    if (lastEpNo < from || lastEpNo > to)
                                        continue;
                                }
                            }
                            jsonPath = Path.Combine(directory, $"bonus_{bonusIdx.ToString().PadLeft(4, '0')}.json");
                            label = "BONUS";
                        }
                        else
                        {
                            int chapterNo = ch.epNo;
                            if (chapterNo > runningMaxEp)
                                runningMaxEp = chapterNo;
                            lastEpNo = chapterNo;
                            if (chapterNo < from)
                                continue;
                            if (chapterNo > to)
                                continue;
                            jsonPath = Path.Combine(directory, $"{(chapterNo + fileNoOffset).ToString().PadLeft(4, '0')}.json");
                            label = $"EP.{chapterNo:D4}";
                        }
                        string encodedName = HttpUtility.HtmlEncode(ch.chapterName);
                        threads.Add(new Thread(() =>
                        {
                            DownloadChapter(ch.chapterId, ch.chapterName, jsonPath, label);
                            if (saveAsEpub && File.Exists(jsonPath))
                            {
                                string html = BuildChapterHtml(encodedName, jsonPath, keepHtml, removeBlank, downloadImage, images);
                                if (html != null)
                                    chapterHtmls[jsonPath] = html;
                            }
                        }));
                        chapterNames.Add((encodedName, jsonPath));
                    }

                    string title = null, author = null, titleEnc = null, authorEnc = null, cover_url = null, coverPath = null;
                    Thread coverThread = null;
                    if (saveAsEpub)
                    {
                        var match = Regex.Match(novelPageHtml, @"productName = '(.+?)';");
                        title = match.Groups[1].Value;
                        match = Regex.Match(novelPageHtml, @"<meta[^]>]+name=[""']author[""'][^]>]+content=[""']([^""']+)[""']");
                        author = match.Success ? match.Groups[1].Value : "";
                        titleEnc = HttpUtility.HtmlEncode(title);
                        authorEnc = HttpUtility.HtmlEncode(author);
                        match = Regex.Match(novelPageHtml, @"href=""(//images\.novelpia\.com/imagebox/cover/.+?\.file)""");
                        string url = match.Groups[1].Value;
                        if (string.IsNullOrEmpty(url))
                        {
                            match = Regex.Match(novelPageHtml, @"src=""(//images\.novelpia\.com/imagebox/cover/.+?\.file)""");
                            url = match.Groups[1].Value;
                        }
                        cover_url = url;
                        coverPath = Path.Combine(directory, "cover.bin");
                        if (downloadImage && !_cancelRequested && !string.IsNullOrEmpty(cover_url))
                        {
                            coverThread = new Thread(() => DownloadImage(cover_url, coverPath, Lang.T("cover"), countProgress: false));
                            coverThread.Start();
                        }
                    }

                    BeginProgressPhase(threads.Count, Lang.T("phase_chapters"));
                    ExecuteThreads(threads, thread_num, interval);
                    EndProgressPhase(Lang.T("phase_chapters"));
                    threads.Clear();
                    coverThread?.Join();
                    if (_novelGaveUp)
                    {
                        Log("  ✗ novel " + novelNo + " skipped: the site refused every chapter request (" + _giveUpReason + "). Open it in the browser to check, then add it again.\r\n");
                        FileLog("=== SKIPPED novel " + novelNo + " (no chapter could be fetched)");
                        try { Directory.Delete(directory, true); } catch { }
                        return;
                    }
                    if (_cancelRequested)
                        Log(Lang.T("cancelled"));
                    else if (_hadFatalError)
                        Log(Lang.T("stop_on_error"));

                    if (saveAsEpub)
                    {
                        var entries = new List<(string name, byte[] data)>();
                        var htmlNames = new List<string>(chapterNames.Count);

                        foreach (var s in chapterNames)
                        {
                            string htmlName = Path.ChangeExtension(Path.GetFileName(s.Item2), "html");
                            htmlNames.Add(htmlName);
                            if (!chapterHtmls.TryGetValue(s.Item2, out string html))
                                continue;
                            entries.Add(("OEBPS/Text/chapter" + htmlName, Encoding.UTF8.GetBytes(html)));
                            File.Delete(s.Item2);
                        }

                        var ncx = new StringBuilder();
                        ncx.Append(EpubTemplate.toc);
                        ncx.Append("<text>").Append(titleEnc).Append("</text>\n</docTitle>\n<navMap>\n");
                        for (int i = 0; i < chapterNames.Count; i++)
                        {
                            ncx.Append($"<navPoint id=\"navPoint-{i + 1}\" playOrder=\"{i + 1}\">\n")
                               .Append("<navLabel>\n<text>").Append(chapterNames[i].Item1).Append("</text>\n</navLabel>\n")
                               .Append("<content src=\"Text/chapter").Append(htmlNames[i]).Append("\" />\n")
                               .Append("</navPoint>\n");
                        }
                        ncx.Append("</navMap>\n</ncx>\n");

                        bool hasCover = downloadImage;

                        var opf = new StringBuilder();
                        opf.Append(EpubTemplate.content1);
                        opf.Append($"<dc:identifier id=\"BookId\" opf:scheme=\"NovelpiaNovelNo\">{novelNo}</dc:identifier>\n");
                        opf.Append("<dc:title>").Append(titleEnc).Append("</dc:title>\n");
                        opf.Append("<dc:language>ko</dc:language>\n");
                        if (!string.IsNullOrEmpty(author))
                            opf.Append("<dc:creator opf:role=\"aut\">").Append(authorEnc).Append("</dc:creator>\n");
                        opf.Append($"<dc:date>{DateTime.UtcNow:yyyy-MM-dd}</dc:date>\n");

                        string coverExt = "jpg";
                        string coverMime = "image/jpeg";
                        if (hasCover && File.Exists(coverPath))
                            DetectImageType(coverPath, out coverExt, out coverMime);
                        var imageExts = new Dictionary<int, string>();
                        var imageMimes = new Dictionary<int, string>();
                        foreach (var kv in images.Paths)
                        {
                            int no = kv.Key;
                            string ip = kv.Value;
                            if (File.Exists(ip) && DetectImageType(ip, out string ie, out string im))
                            { imageExts[no] = ie; imageMimes[no] = im; }
                            else { imageExts[no] = "jpg"; imageMimes[no] = "image/jpeg"; }
                        }
                        var orderedImageNos = images.Keys.OrderBy(k => k).ToArray();

                        for (int i = 0; i < entries.Count; i++)
                        {
                            var (n, d) = entries[i];
                            string s = Encoding.UTF8.GetString(d);
                            s = Regex.Replace(s, @"src=""\.\./Images/(\d+)\.__EXT__""", m =>
                            {
                                int k = int.Parse(m.Groups[1].Value);
                                string e2 = imageExts.ContainsKey(k) ? imageExts[k] : "jpg";
                                return $"src=\"../Images/{k}.{e2}\"";
                            });
                            entries[i] = (n, Encoding.UTF8.GetBytes(s));
                        }
                        if (hasCover)
                            opf.Append($"<meta name=\"cover\" content=\"cover-img\"/>\n");
                        opf.Append(EpubTemplate.content2_head);
                        if (hasCover)
                        {
                            opf.Append($"<item id=\"cover.html\" href=\"Text/cover.html\" media-type=\"application/xhtml+xml\"/>\n");
                            opf.Append($"<item id=\"cover-img\" href=\"Images/cover.{coverExt}\" media-type=\"{coverMime}\"/>\n");
                        }
                        for (int i = 0; i < chapterNames.Count; i++)
                            opf.Append($"<item id=\"chapter{htmlNames[i]}\" href=\"Text/chapter{htmlNames[i]}\" media-type=\"application/xhtml+xml\"/>\n");
                        foreach (int no in orderedImageNos)
                            opf.Append($"<item id=\"img{no}\" href=\"Images/{no}.{imageExts[no]}\" media-type=\"{imageMimes[no]}\"/>\n");
                        opf.Append("</manifest>\n<spine toc=\"ncx\">\n");
                        if (hasCover)
                            opf.Append("<itemref idref=\"cover.html\"/>\n");
                        for (int i = 0; i < chapterNames.Count; i++)
                            opf.Append($"<itemref idref=\"chapter{htmlNames[i]}\"/>\n");
                        opf.Append("</spine>\n");
                        if (hasCover)
                            opf.Append("<guide>\n<reference type=\"cover\" title=\"Cover\" href=\"Text/cover.html\"/>\n</guide>\n");
                        opf.Append("</package>\n");

                        if (File.Exists(path))
                            File.Delete(path);

                        var now = DateTimeOffset.Now;
                        using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write))
                        using (var zip = new EpubZipWriter(fs, compress))
                        {
                            zip.AddEntry("mimetype", "application/epub+zip", now);
                            zip.AddEntry("META-INF/container.xml", EpubTemplate.container, now);
                            zip.AddEntry("OEBPS/Styles/sgc-toc.css", EpubTemplate.sgctoc, now);
                            zip.AddEntry("OEBPS/Styles/Stylesheet.css", EpubTemplate.Stylesheet(vertical, gothic), now);
                            if (hasCover)
                                zip.AddEntry("OEBPS/Text/cover.html", EpubTemplate.cover.Replace("__COVER_EXT__", coverExt), now);
                            if (hasCover && File.Exists(coverPath))
                                zip.AddEntry($"OEBPS/Images/cover.{coverExt}", File.ReadAllBytes(coverPath), now);
                            foreach (int no in orderedImageNos)
                            {
                                if (!images.TryGetPath(no, out string ip))
                                    continue;
                                if (File.Exists(ip))
                                    zip.AddEntry($"OEBPS/Images/{no}.{imageExts[no]}", File.ReadAllBytes(ip), now);
                            }
                            foreach (var entry in entries)
                                zip.AddEntry(entry.name, entry.data, now);
                            zip.AddEntry("OEBPS/toc.ncx", ncx.ToString(), now);
                            zip.AddEntry("OEBPS/content.opf", opf.ToString(), now);
                        }
                    }
                    else
                    {
                        using (var file = new StreamWriter(path, false))
                        {
                            var serializer = new JavaScriptSerializer();
                            chapterNames.ForEach(s =>
                            {
                                file.Write($"{HttpUtility.HtmlDecode(s.Item1)}\n\n");
                                if (!File.Exists(s.Item2))
                                    return;
                                using (var reader = new StreamReader(s.Item2, Encoding.UTF8))
                                {
                                    var texts = serializer.Deserialize<Dictionary<string, object>>(reader.ReadToEnd());
                                    var carry = new List<string>();
                                    foreach (var text in (ArrayList)texts["s"])
                                    {
                                        var textDict = (Dictionary<string, object>)text;
                                        string textStr = (string)textDict["text"];
                                        if (textStr.Contains("cover-wrapper"))
                                            continue;
                                        if (!keepHtml)
                                            textStr = Regex.Replace(textStr, @"<img.+?>", "");
                                        textStr = CleanText(textStr, keepHtml, ref carry);
                                        if (textStr == "")
                                        {
                                            if (!removeBlank)
                                                file.WriteLine();
                                            continue;
                                        }
                                        textStr = HttpUtility.HtmlDecode(textStr);
                                        if (font_mapping != null)
                                            textStr = font_mapping.DecodeText(textStr);
                                        file.WriteLine(textStr);
                                    }
                                }
                                file.Write("\n");
                                File.Delete(s.Item2);
                            });
                        }
                    }
                    Directory.Delete(directory, true);
                    Log(Lang.T("download_done") + Lang.T("sep"));
                    FileLog("=== END novel " + novelNo + " -> " + path);
                }
                catch (Exception ex)
                {
                    Log("  ✗ novel " + novelNo + " stopped by an error: " + ex.Message + "\r\n");
                    FileLog(ex.ToString());
                }
                finally
                {
                    Invoke(new Action(() =>
                    {
                        _running = false;
                        DownloadButton.Enabled = true;
                        DownloadButton.Text = Lang.T("btn_download");
                        onAllDone?.Invoke();
                        _cancelRequested = false;
                    }));
                }
            });
        }

        private volatile bool _stopOnError;
        private volatile bool _hadFatalError;
        private int _retryCount;

        private class ImageContext
        {
            private int _next = 1;
            private readonly ConcurrentDictionary<int, string> _paths = new ConcurrentDictionary<int, string>();

            public int GetNextNo() => Interlocked.Increment(ref _next);
            public void SetPath(int no, string path) => _paths[no] = path;
            public bool TryGetPath(int no, out string path) => _paths.TryGetValue(no, out path);
            public IEnumerable<KeyValuePair<int, string>> Paths => _paths;
            public IEnumerable<int> Keys => _paths.Keys;
        }

        // A failed chapter is never given up on: wait RetryWaitSeconds, then try again, until it
        // works or Stop is pressed. (The Retry box now only applies to image downloads.)
        private const int RetryWaitSeconds = 30;

        // Queue runs only: if a novel has not delivered a single chapter after this many tries and the
        // site keeps answering with the same pop-up page, skip that novel so the rest of the queue can
        // go on (about 5 minutes). Set to 0 to retry forever like a single download.
        private const int QueueGiveUpAttempts = 10;
        // The adult/identity pop-up is a clear refusal, so it needs fewer tries before the novel is skipped.
        private const int IdentityGiveUpAttempts = 3;
        private volatile bool _novelGaveUp;
        private string _giveUpReason = "";

        private void DownloadChapter(string chapterId, string chapterName, string jsonPath, string label)
        {
            string prefix = string.IsNullOrEmpty(label) ? "" : label + " ";
            for (int attempt = 1; ; attempt++)
            {
                if (_cancelRequested || _hadFatalError) { Interlocked.Increment(ref _progress_skip); return; }
                bool htmlReply = false;
                bool identityRefusal = false;
                string replyText = "";
                try
                {
                    string resp = PostRequest($"https://novelpia.com/proc/viewer_data/{chapterId}", novelpia.loginkey, null, "https://novelpia.com/");
                    if (string.IsNullOrEmpty(resp))
                        throw new Exception("empty response");
                    // A real chapter reply holds its text lines under "s". Anything else (a limit
                    // or error message sent with a normal 200 reply) is a failure, not a chapter.
                    bool hasChapterText = Regex.IsMatch(resp, "\"s\"\\s*:\\s*\\[");
                    if (!hasChapterText && resp.Contains("본인인증"))
                    {
                        // Only a reply WITHOUT chapter text counts as the identity-check refusal (a real
                        // chapter may contain the word). The site's own message is written to the log.
                        replyText = DescribeReply(resp);
                        LogRawReply(chapterId, resp);
                        identityRefusal = true;
                        throw new Exception("identity verification required (본인인증): " + replyText);
                    }
                    if (!hasChapterText)
                    {
                        htmlReply = resp.TrimStart().StartsWith("<");
                        replyText = DescribeReply(resp);
                        if (htmlReply) LogRawReply(chapterId, resp);
                        throw new Exception("no chapter text in reply: " + replyText);
                    }
                    using (var file = new StreamWriter(jsonPath, false))
                        file.Write(resp);
                    Interlocked.Increment(ref _progress_done);
                    InsertLineAboveProgress($"  ✓ {prefix}{chapterName}");
                    UpdateProgressThrottled();
                    return;
                }
                catch (Exception ex)
                {
                    if (QueueGiveUpAttempts > 0 && _queueRunning
                        && ((htmlReply && attempt >= QueueGiveUpAttempts) || (identityRefusal && attempt >= IdentityGiveUpAttempts))
                        && Volatile.Read(ref _progress_done) == 0)
                    {
                        _giveUpReason = replyText;
                        _novelGaveUp = true;
                        _hadFatalError = true;
                        Interlocked.Increment(ref _progress_skip);
                        InsertLineAboveProgress($"  ✗ {prefix}{chapterName}  attempt {attempt} failed [{DescribeError(ex)}], giving up on this novel");
                        return;
                    }
                    InsertLineAboveProgress($"  ! {prefix}{chapterName}  attempt {attempt} failed [{DescribeError(ex)}], retrying in {RetryWaitSeconds}s");
                    SleepInterruptible(RetryWaitSeconds * 1000);
                }
            }
        }

        // Short, readable summary of a reply that is not chapter data (key=value pairs).
        private static string DescribeReply(string resp)
        {
            string text;
            if (resp != null && resp.TrimStart().StartsWith("<"))
            {
                // A pop-up/HTML page: show only the visible words, not the markup.
                text = Regex.Replace(resp, @"<(script|style)[^>]*>.*?</\1>", " ", RegexOptions.Singleline | RegexOptions.IgnoreCase);
                text = Regex.Replace(text, @"<[^>]+>", " ");
                text = HttpUtility.HtmlDecode(text);
                text = Regex.Replace(text, @"\s+", " ").Trim();
                if (text.Length == 0) text = "(HTML page with no visible text)";
                text = "popup: " + text;
            }
            else
            {
                try
                {
                    var d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(resp);
                    var parts = new List<string>();
                    foreach (var kv in d)
                        parts.Add(kv.Key + "=" + kv.Value);
                    text = string.Join("; ", parts);
                }
                catch { text = resp; }
                text = Regex.Replace(text ?? "", @"\s+", " ").Trim();
            }
            return text.Length > 300 ? text.Substring(0, 300) : text;
        }

        // Writes the start of an HTML reply to the log file once per different page, so the exact
        // wording and markup can be read later.
        private static readonly HashSet<string> _rawReplySeen = new HashSet<string>();
        private void LogRawReply(string chapterId, string resp)
        {
            string visible = DescribeReply(resp);
            lock (_rawReplySeen)
            {
                if (!_rawReplySeen.Add(visible)) return;
            }
            string raw = Regex.Replace(resp, @"\s+", " ").Trim();
            if (raw.Length > 2000) raw = raw.Substring(0, 2000);
            FileLog("  (raw reply for chapter id " + chapterId + ") " + raw);
        }

        // Short reason for a failed request, shown in the log (HTTP status plus the start of the reply).
        private static string DescribeError(Exception ex)
        {
            var we = ex as WebException;
            if (we != null && we.Response is HttpWebResponse hr)
            {
                string body = "";
                try { using (var sr = new StreamReader(hr.GetResponseStream())) body = sr.ReadToEnd(); } catch { }
                body = Regex.Replace(body ?? "", @"\s+", " ").Trim();
                if (body.Length > 100) body = body.Substring(0, 100);
                return "HTTP " + (int)hr.StatusCode + " " + hr.StatusCode + (body.Length > 0 ? ": " + body : "");
            }
            return string.IsNullOrEmpty(ex.Message) ? ex.GetType().Name : ex.Message;
        }

        private string CleanText(string textStr, bool keepHtml, ref List<string> carry)
        {
            // Some novels send every space as &nbsp; (or a raw U+00A0). Turn those into normal
            // spaces so words wrap properly and the EPUB source stays readable.
            textStr = textStr.Replace("&nbsp;", " ").Replace("\u00A0", " ");
            textStr = Regex.Replace(textStr, @"<p style='height: 0px; width: 0px;.+?>.*?</p>", "");
            if (!keepHtml)
            {
                textStr = Regex.Replace(textStr, @"</?[^>]+>", "");
            }
            else
            {
                // Preserve cross-segment styling while keeping each <p>...</p> valid XHTML.
                // Novelpia splits a single styled span across segments: a bare "<b><i>"
                // line, then a plain-text line, then "</i></b>". So we reopen the tags
                // still open from the previous segment (carry) at the start of this one,
                // close everything again before </p>, and forward the still-open set as
                // the next segment's carry. Each <p> stays self-balanced; the bold/italic
                // span is retained on every line it covers.
                var sb = new StringBuilder();
                var stack = new List<string>(carry);
                foreach (string open in carry)
                    sb.Append('<').Append(open).Append('>');
                int pos = 0;
                var tagMatches = Regex.Matches(textStr, @"<(/?)([a-zA-Z][a-zA-Z0-9]*)([^>]*)>");
                foreach (Match m in tagMatches)
                {
                    sb.Append(textStr.Substring(pos, m.Index - pos));
                    string tagName = m.Groups[2].Value.ToLower();
                    bool isClose = m.Groups[1].Value == "/";
                    bool selfClose = m.Value.EndsWith("/>") || tagName == "img" || tagName == "br" || tagName == "hr";
                    if (selfClose)
                    {
                        sb.Append(m.Value);
                    }
                    else if (isClose)
                    {
                        // Pop the nearest matching open, closing any nested tags first.
                        int idx = -1;
                        for (int k = stack.Count - 1; k >= 0; k--)
                            if (TagNameOf(stack[k]) == tagName) { idx = k; break; }
                        if (idx >= 0)
                        {
                            for (int k = stack.Count - 1; k >= idx; k--)
                                sb.Append("</").Append(TagNameOf(stack[k])).Append('>');
                            stack.RemoveRange(idx, stack.Count - idx);
                        }
                    }
                    else
                    {
                        stack.Add(tagName + m.Groups[3].Value);
                        sb.Append(m.Value);
                    }
                    pos = m.Index + m.Length;
                }
                sb.Append(textStr.Substring(pos));
                for (int k = stack.Count - 1; k >= 0; k--)
                    sb.Append("</").Append(TagNameOf(stack[k])).Append('>');
                carry = stack;
                textStr = sb.ToString();
            }
            return textStr.Replace("\n", "").Replace("\r", "");
        }

        private static string TagNameOf(string fullOpen)
        {
            int sp = fullOpen.IndexOf(' ');
            return sp > 0 ? fullOpen.Substring(0, sp) : fullOpen;
        }

        private string BuildChapterHtml(string encodedName, string jsonPath, bool keepHtml, bool removeBlank, bool downloadImage, ImageContext images)
        {
            try
            {
                var sb = new StringBuilder();
                sb.Append(EpubTemplate.chapter);
                sb.Append("<h1>").Append(encodedName).Append("</h1>\n<p>&nbsp;</p>\n");
                var serializer = new JavaScriptSerializer();
                using (var reader = new StreamReader(jsonPath, Encoding.UTF8))
                {
                    var texts = serializer.Deserialize<Dictionary<string, object>>(reader.ReadToEnd());
                    var carry = new List<string>();
                    foreach (var text in (ArrayList)texts["s"])
                    {
                        var textDict = (Dictionary<string, object>)text;
                        string textStr = (string)textDict["text"];
                        var imatch = Regex.Match(textStr, @"<img.+?src=""(.+?)"".+?>");
                        if (imatch.Success)
                        {
                            if (!textStr.Contains("cover-wrapper"))
                            {
                                if (downloadImage)
                                {
                                    int imageNo = images.GetNextNo();
                                    string image_url = imatch.Groups[1].Value;
                                    string imgPath = Path.Combine(Path.GetDirectoryName(jsonPath), $"img_{imageNo}.bin");
                                    images.SetPath(imageNo, imgPath);
                                    if (!_cancelRequested && !_hadFatalError)
                                        DownloadImage(image_url, imgPath, Lang.T("illustration"), countProgress: false);
                                    textStr = Regex.Replace(textStr, @"<img.+?src="".+?"".+?>",
                                        $"<img alt=\"{imageNo}\" src=\"../Images/{imageNo}.__EXT__\" width=\"100%\"/>");
                                    sb.Append("<p>").Append(textStr).Append("</p>\n");
                                }
                                else if (!removeBlank)
                                {
                                    sb.Append("<p></p>\n");
                                }
                            }
                            continue;
                        }
                        textStr = CleanText(textStr, keepHtml, ref carry);
                        if (string.IsNullOrWhiteSpace(textStr))
                        {
                            if (!removeBlank)
                                sb.Append("<p></p>\n");
                            continue;
                        }
                        if (font_mapping != null)
                            textStr = font_mapping.DecodeText(textStr);
                        sb.Append("<p>").Append(textStr).Append("</p>\n");
                    }
                }
                sb.Append("</body>\n</html>\n");
                return sb.ToString();
            }
            catch (Exception ex)
            {
                InsertLineAboveProgress($"  ✗ {encodedName}  ({ex.Message})");
                return null;
            }
        }

        // File log. Every line shown in the log box is also appended to logs\log_<start time>.txt
        // next to the exe, written straight to disk so a crash or power cut loses nothing.
        // Lines with a failed chapter or image also go to logs\failed.txt. Passwords and the
        // login key are never written here.
        private static readonly object _fileLogLock = new object();
        private static string _logDir, _logPath;
        private string _logNovel = "";

        private static void AppendToFile(string path, string text)
        {
            bool isNew = !File.Exists(path);
            using (var fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite, 4096, FileOptions.WriteThrough))
            {
                if (isNew)
                {
                    byte[] bom = Encoding.UTF8.GetPreamble();
                    fs.Write(bom, 0, bom.Length);
                }
                byte[] bytes = Encoding.UTF8.GetBytes(text);
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(true);
            }
        }

        private void FileLog(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            try
            {
                lock (_fileLogLock)
                {
                    if (_logPath == null)
                    {
                        _logDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs");
                        Directory.CreateDirectory(_logDir);
                        _logPath = Path.Combine(_logDir, "log_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".txt");
                    }
                    string novel = _logNovel;
                    string prefix = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + (string.IsNullOrEmpty(novel) ? " " : " [" + novel + "] ");
                    var sb = new StringBuilder();
                    foreach (string line in text.Replace("\r\n", "\n").Split('\n'))
                    {
                        if (line.Trim().Length == 0) continue;
                        sb.Append(prefix).Append(line.TrimEnd()).Append("\r\n");
                    }
                    string block = sb.ToString();
                    AppendToFile(_logPath, block);
                    if (text.Contains("✗"))
                        AppendToFile(Path.Combine(_logDir, "failed.txt"), block);
                }
            }
            catch { }
        }

        private void Log(string message, bool logged = false)
        {
            if (!logged) FileLog(message);
            if (InvokeRequired)
                Invoke(new Action(() => Log(message, true)));
            else
            {
                ConsoleBox.AppendText(message);
                _lastLineStart = -1;
                ConsoleBox.SelectionStart = ConsoleBox.TextLength;
                ConsoleBox.ScrollToCaret();
            }
        }

        private static string BuildProgressBar(int current, int total, int width)
        {
            if (total <= 0) return $"[{new string('░', width)}]";
            int filled = (int)Math.Round((double)current / total * width);
            if (filled > width) filled = width;
            return $"[{new string('█', filled)}{new string('░', width - filled)}]";
        }

        private string BuildProgressLine(string suffix = null)
        {
            int done = _progress_done;
            int fail = _progress_fail;
            int total = _progress_total;
            int processed = done + fail;
            string bar = BuildProgressBar(processed, total, 20);
            string tail = suffix ?? Lang.T("progress_tail", done, fail);
            return $"{bar} [{processed}/{total}] {tail}";
        }

        private void UpdateProgress(string suffix = null)
        {
            string line = BuildProgressLine(suffix);
            if (InvokeRequired)
                BeginInvoke(new Action(() => ReplaceLastLine(line)));
            else
                ReplaceLastLine(line);
        }

        private void UpdateProgressThrottled(bool force = false, int intervalMs = 80)
        {
            long now = DateTime.UtcNow.Ticks;
            long last = Interlocked.Read(ref _lastProgressTicks);
            long intervalTicks = intervalMs * TimeSpan.TicksPerMillisecond;
            if (!force && now - last < intervalTicks) return;
            if (Interlocked.CompareExchange(ref _lastProgressTicks, now, last) != last) return;
            UpdateProgress();
        }

        private void BeginProgressPhase(int total, string header)
        {
            if (InvokeRequired)
            {
                Invoke(new Action(() => BeginProgressPhase(total, header)));
                return;
            }
            _progress_total = total;
            _progress_done = 0;
            _progress_fail = 0;
            _progress_skip = 0;
            _lastProgressTicks = 0;
            FileLog(header + " (" + total + " items)");
            ConsoleBox.AppendText(header + "\r\n");
            _lastLineStart = ConsoleBox.TextLength;
            ConsoleBox.AppendText(BuildProgressLine());
            ConsoleBox.SelectionStart = ConsoleBox.TextLength;
            ConsoleBox.ScrollToCaret();
        }

        private void EndProgressPhase(string doneLabel)
        {
            if (InvokeRequired)
            {
                Invoke(new Action(() => EndProgressPhase(doneLabel)));
                return;
            }
            string summary = _cancelRequested
                ? Lang.T("progress_summary_cancel", doneLabel, _progress_done, _progress_fail, _progress_total)
                : Lang.T("progress_summary_done", doneLabel, _progress_done, _progress_fail, _progress_total);
            FileLog(summary);
            ReplaceLastLine(summary);
            ConsoleBox.AppendText("\r\n");
            _lastLineStart = -1;
        }

        private void ReplaceLastLine(string text)
        {
            int start = _lastLineStart >= 0 ? _lastLineStart : ConsoleBox.TextLength;
            int len = ConsoleBox.TextLength - start;
            ConsoleBox.Select(start, len);
            ConsoleBox.SelectedText = text;
            ConsoleBox.SelectionStart = ConsoleBox.TextLength;
            ConsoleBox.ScrollToCaret();
        }

        private void InsertLineAboveProgress(string text, bool logged = false)
        {
            if (!logged) FileLog(text);
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => InsertLineAboveProgress(text, true)));
                return;
            }
            if (_lastLineStart < 0)
            {
                ConsoleBox.AppendText(text + "\r\n");
                ConsoleBox.SelectionStart = ConsoleBox.TextLength;
                ConsoleBox.ScrollToCaret();
                return;
            }
            string progressLine = BuildProgressLine();
            int start = _lastLineStart;
            int len = ConsoleBox.TextLength - start;
            string replacement = text + "\r\n" + progressLine;
            ConsoleBox.Select(start, len);
            ConsoleBox.SelectedText = replacement;
            _lastLineStart = start + text.Length + 2;
            ConsoleBox.SelectionStart = ConsoleBox.TextLength;
            ConsoleBox.ScrollToCaret();
        }

        private void DownloadImage(string url, string path, string type, bool countProgress = true)
        {
            if (_cancelRequested || _hadFatalError) { if (countProgress) Interlocked.Increment(ref _progress_skip); return; }
            if (!url.StartsWith("http"))
                url = "https:" + url;
            string label = $"{type} {Path.GetFileNameWithoutExtension(path)}";
            int retry = _retryCount;
            for (int attempt = 0; attempt <= retry; attempt++)
            {
                if (_cancelRequested || _hadFatalError) { if (countProgress) Interlocked.Increment(ref _progress_skip); return; }
                try
                {
                    var request = (HttpWebRequest)WebRequest.Create(url);
                    request.Method = "GET";
                    request.UserAgent = "Mozilla/5.0 (Linux; Android 6.0; Nexus 5 Build/MRA58N) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/112.0.0.0 Mobile Safari/537.36";
                    request.Timeout = 30000;
                    request.ReadWriteTimeout = 30000;
                    using (var response = (HttpWebResponse)request.GetResponse())
                    using (var src = response.GetResponseStream())
                    using (var dst = new FileStream(path, FileMode.Create, FileAccess.Write))
                    {
                        if (src.CanTimeout) src.ReadTimeout = 30000;
                        var buf = new byte[81920];
                        int n;
                        while ((n = src.Read(buf, 0, buf.Length)) > 0)
                        {
                            if (_cancelRequested || _hadFatalError) return;
                            dst.Write(buf, 0, n);
                        }
                    }
                    if (countProgress) Interlocked.Increment(ref _progress_done);
                    InsertLineAboveProgress($"  ✓ {label}");
                    if (countProgress) UpdateProgressThrottled();
                    return;
                }
                catch
                {
                    try { if (File.Exists(path)) File.Delete(path); } catch { }
                    if (attempt < retry)
                        InsertLineAboveProgress(Lang.T("chapter_retry", attempt + 1, retry).TrimEnd('\r', '\n'));
                    else
                    {
                        if (countProgress) Interlocked.Increment(ref _progress_fail);
                        InsertLineAboveProgress($"  ✗ {label}  ({url})");
                        if (countProgress) UpdateProgressThrottled(force: true);
                        if (_stopOnError) _hadFatalError = true;
                    }
                }
            }
        }

        // Pacing. The Interval box sets the minimum pause between chapter batches; a random
        // extra of up to JitterSpreadSeconds is added each time (interval 4.0 gives 4.0-5.0 s).
        // Threads inside a batch are started a little apart instead of all at once.
        // An interval of 0 keeps the old behaviour (no pause, no stagger).
        private const double JitterSpreadSeconds = 1.0;
        private const int StaggerMinMs = 300, StaggerMaxMs = 900;
        private const int QueuePauseMinSec = 10, QueuePauseMaxSec = 30;
        private static readonly Random _rng = new Random();

        private static double RandRange(double min, double max)
        {
            lock (_rng) return min + _rng.NextDouble() * (max - min);
        }

        private void SleepInterruptible(int ms)
        {
            while (ms > 0 && !_cancelRequested && !_hadFatalError)
            {
                int step = ms < 250 ? ms : 250;
                Thread.Sleep(step);
                ms -= step;
            }
        }

        private void ExecuteThreads(List<Thread> threads, int batch_size, float interval)
        {
            for (int i = 0; i < threads.Count; i += batch_size)
            {
                if (_cancelRequested || _hadFatalError) break;
                int remain = threads.Count - i;
                int limit = batch_size < remain ? batch_size : remain;
                for (int j = 0; j < limit; j++)
                {
                    threads[i + j].Start();
                    if (interval > 0 && j < limit - 1)
                        SleepInterruptible((int)RandRange(StaggerMinMs, StaggerMaxMs));
                }
                for (int j = 0; j < limit; j++)
                    threads[i + j].Join();
                if (_cancelRequested || _hadFatalError) break;
                if (interval > 0)
                    SleepInterruptible((int)((interval + RandRange(0, JitterSpreadSeconds)) * 1000));
            }
        }

        // Optional: if a file called cookie.txt sits next to the exe, its content (the browser's whole
        // Cookie header) is sent with every request instead of LOGINKEY alone.
        private static string CookieFilePath => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "cookie.txt");

        private static string ReadCookieFile()
        {
            try
            {
                if (!File.Exists(CookieFilePath)) return null;
                string c = File.ReadAllText(CookieFilePath);
                c = Regex.Replace(c, @"^\s*cookie\s*:\s*", "", RegexOptions.IgnoreCase);
                c = Regex.Replace(c, @"[\r\n]+", " ").Trim();
                return c.Length > 0 ? c : null;
            }
            catch { return null; }
        }

        private const string DefaultUserAgent = "Mozilla/5.0 (Linux; Android 6.0; Nexus 5 Build/MRA58N) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/112.0.0.0 Mobile Safari/537.36";

        // Optional: useragent.txt next to the exe holds your browser's User-Agent line. Use it together
        // with cookie.txt so the requests come from the same "browser" the cookies belong to.
        private static string ReadUserAgentFile()
        {
            try
            {
                string p = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "useragent.txt");
                if (!File.Exists(p)) return null;
                string u = Regex.Replace(File.ReadAllText(p), @"[\r\n]+", " ").Trim();
                return u.Length > 0 ? u : null;
            }
            catch { return null; }
        }

        private static string BuildUserAgent()
        {
            return ReadUserAgentFile() ?? DefaultUserAgent;
        }

        private static string DescribeUserAgent()
        {
            return ReadUserAgentFile() != null ? "user agent from useragent.txt" : "default Android user agent";
        }

        private static string BuildCookie(string loginkey)
        {
            string fromFile = ReadCookieFile();
            if (fromFile != null) return fromFile;
            // Normal case: send back what the site set when the app logged in (like a browser would).
            if (!string.IsNullOrEmpty(Novelpia.SessionCookie) && Novelpia.SessionKey == loginkey)
                return Novelpia.SessionCookie;
            return $"LOGINKEY={loginkey};";
        }

        // The site keeps "adult mode" per login session. A fresh login starts with it off, and
        // 19+ novels then answer with the adult/identity popup even for a verified account.
        // This sends the same request as the adult switch on the site (/proc/member_adt_mode,
        // option=on). The server decides: "OK" = switched on, "auth" = the account is not
        // identity-verified (nothing more to do), "login" = the session is not logged in.
        private void EnableAdultMode()
        {
            try
            {
                string r = PostRequest("https://novelpia.com/proc/member_adt_mode", novelpia.loginkey, "option=on", "https://novelpia.com/");
                string t = (r ?? "").Trim();
                if (t.Length > 80) t = t.Substring(0, 80);
                Log("  Adult mode request: " + t + "\r\n");
                FileLog("adult mode request reply: " + t);
            }
            catch (Exception ex)
            {
                Log("  Adult mode request failed: " + ex.Message + "\r\n");
                FileLog("adult mode request failed: " + ex.Message);
            }
        }

        // What is being sent, for the log: cookie names only, never values.
        private string DescribeCookies()
        {
            string c = ReadCookieFile();
            if (c == null && !string.IsNullOrEmpty(Novelpia.SessionCookie) && Novelpia.SessionKey == novelpia.loginkey)
                return "login session (" + Novelpia.SessionNote + "), " + DescribeUserAgent();
            if (c == null)
                return "LOGINKEY only (key " + (string.IsNullOrEmpty(novelpia.loginkey) ? "EMPTY" : novelpia.loginkey.Length + " chars") + "), " + DescribeUserAgent();
            var names = c.Split(';').Select(p => p.Split('=')[0].Trim()).Where(n => n.Length > 0).ToList();
            return "cookie.txt (" + names.Count + " cookies: " + string.Join(", ", names)
                + (names.Contains("LOGINKEY") ? "" : "; WARNING no LOGINKEY in it") + "), " + DescribeUserAgent();
        }

        private static string PostRequest(string url, string loginkey, string data = null, string referer = null)
        {
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.Method = "POST";
            request.UserAgent = BuildUserAgent();
            request.ContentType = "application/x-www-form-urlencoded; charset=UTF-8";
            request.Headers.Add("cookie", BuildCookie(loginkey));
            if (!string.IsNullOrEmpty(referer))
                request.Referer = referer;
            if (!string.IsNullOrEmpty(data))
            {
                using (var streamWriter = new StreamWriter(request.GetRequestStream()))
                {
                    streamWriter.Write(data);
                }
            }
            var response = (HttpWebResponse)request.GetResponse();
            using (var streamReader = new StreamReader(response.GetResponseStream()))
            {
                return streamReader.ReadToEnd();
            }
        }

        private static string GetRequest(string url, string loginkey)
        {
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.Method = "GET";
            request.UserAgent = BuildUserAgent();
            request.Headers.Add("cookie", BuildCookie(loginkey));
            var response = (HttpWebResponse)request.GetResponse();
            using (var streamReader = new StreamReader(response.GetResponseStream()))
            {
                return streamReader.ReadToEnd();
            }
        }

        private static bool DetectImageType(string path, out string ext, out string mime)
        {
            ext = "jpg";
            mime = "image/jpeg";
            try
            {
                byte[] head = new byte[16];
                int n;
                using (var fs = File.OpenRead(path))
                    n = fs.Read(head, 0, head.Length);
                if (n >= 8 && head[0] == 0x89 && head[1] == 0x50 && head[2] == 0x4E && head[3] == 0x47
                    && head[4] == 0x0D && head[5] == 0x0A && head[6] == 0x1A && head[7] == 0x0A)
                { ext = "png"; mime = "image/png"; return true; }
                if (n >= 3 && head[0] == 0xFF && head[1] == 0xD8 && head[2] == 0xFF)
                { ext = "jpg"; mime = "image/jpeg"; return true; }
                if (n >= 6 && head[0] == 0x47 && head[1] == 0x49 && head[2] == 0x46 && head[3] == 0x38
                    && (head[4] == 0x37 || head[4] == 0x39) && head[5] == 0x61)
                { ext = "gif"; mime = "image/gif"; return true; }
                if (n >= 12 && head[0] == 0x52 && head[1] == 0x49 && head[2] == 0x46 && head[3] == 0x46
                    && head[8] == 0x57 && head[9] == 0x45 && head[10] == 0x42 && head[11] == 0x50)
                { ext = "webp"; mime = "image/webp"; return true; }
                if (n >= 2 && head[0] == 0x42 && head[1] == 0x4D)
                { ext = "bmp"; mime = "image/bmp"; return true; }
                return false;
            }
            catch
            {
                return false;
            }
        }

        private void LoginButton1_Click(object sender, EventArgs e)
        {
            string email = EmailText.Text;
            string password = PasswordText.Text;
            if (novelpia.Login(email, password))
            {
                Log(Lang.T("login_ok"));
                LoginkeyText.Text = novelpia.loginkey;
            }
            else
            {
                Log(Lang.T("login_fail"));
            }
        }

        private void LoginButton2_Click(object sender, EventArgs e)
        {
            novelpia.loginkey = LoginkeyText.Text;
        }

        private void MainWin_FormClosed(object sender, FormClosedEventArgs e)
        {
            var config_dict = new Dictionary<string, dynamic>
            {
                { "language", Lang.Current },
                { "thread_num", ThreadNum.Value },
                { "interval_num", IntervalNum.Value },
                { "email", EmailText.Text },
                { "wd", PasswordText.Text },
                { "loginkey", LoginkeyText.Text },
                { "mapping_path", FontBox.Text },
                { "output_dir", OutputDirText.Text },
                { "include_notice", NoticeCheck.Checked },
                { "remove_blank", RemoveBlankCheck.Checked },
                { "keep_html", KeepHtmlCheck.Checked },
                { "retry_num", RetryNum.Value },
                { "compress", CompressCheck.Checked },
                { "download_image", DownloadImageCheck.Checked },
                { "stop_on_error", StopOnErrorCheck.Checked },
                { "include_novel_no", IncludeNovelNoCheck.Checked },
                { "include_chapter_range", IncludeChapterRangeCheck.Checked },
                { "vertical", VerticalCheck.Checked },
                { "gothic", GothicCheck.Checked },
                { "bonus_never", BonusNeverCheck.Checked },
                { "bonus_always", BonusAlwaysCheck.Checked },
                { "new_numbering", NewNumberingCheck.Checked },
                { "chapter_plus_one", ChapterPlusOneCheck.Checked }
            };
            using (StreamWriter sw = new StreamWriter("config.json"))
            {
                sw.Write(new JavaScriptSerializer().Serialize(config_dict));
            }
        }

        private void FromCheck_CheckedChanged(object sender, EventArgs e)
        {
            FromNum.Enabled = FromCheck.Checked;
            FromLabel.Enabled = FromCheck.Checked;
        }

        private void ToCheck_CheckedChanged(object sender, EventArgs e)
        {
            ToNum.Enabled = ToCheck.Checked;
            ToLabel.Enabled = ToCheck.Checked;
        }

        private void FontButton_Click(object sender, EventArgs e)
        {
            OpenFileDialog ofd = new OpenFileDialog
            {
                Filter = "|*.json"
            };
            if (ofd.ShowDialog() == DialogResult.OK)
                font_mapping = new FontMapping(FontBox.Text = ofd.FileName);
        }

        private void FontBox_KeyPress(object sender, KeyPressEventArgs e)
        {
            if (e.KeyChar == '\r')
                font_mapping = new FontMapping(FontBox.Text);
        }
    }
}
