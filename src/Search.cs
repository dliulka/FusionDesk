using System;
using System.Collections.Generic;
using System.Data.OleDb;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;

namespace FusionDesk
{
    /// <summary>One row of the island's search results.</summary>
    class SearchItem
    {
        public const int KindApp = 0, KindSetting = 1, KindFile = 2, KindWeb = 3, KindPending = 4;
        public int Kind;
        public int Score;                                  // how well the row matched the query, higher = better
        public string Title = "", Sub = "", Target = "";   // Target: app path, Settings URI, file path or web address
    }

    /// <summary>Search over installed apps, Settings pages and the Windows Search index (files).</summary>
    static class Search
    {
        class Page
        {
            public readonly string Title, Keys, Target;
            public Page(string title, string keys, string target) { Title = title; Keys = keys; Target = target; }
        }

        // Settings pages with Russian and English keywords (lower case)
        static readonly Page[] PageTable =
        {
            new Page("Wi-Fi", "wi-fi wifi сеть беспроводная интернет network", "ms-settings:network-wifi"),
            new Page("Bluetooth", "bluetooth блютуз устройства devices", "ms-settings:bluetooth"),
            new Page("Звук", "звук громкость динамики микрофон sound volume", "ms-settings:sound"),
            new Page("Экран", "экран дисплей разрешение яркость монитор display screen", "ms-settings:display"),
            new Page("Питание и спящий режим", "питание сон спящий режим батарея power sleep", "ms-settings:powersleep"),
            new Page("Сеть и интернет", "сеть интернет прокси network internet proxy", "ms-settings:network"),
            new Page("Режим полёта", "режим полета полёта авиарежим airplane flight", "ms-settings:network-airplanemode"),
            new Page("VPN", "vpn впн", "ms-settings:network-vpn"),
            new Page("Точка доступа", "точка доступа hotspot мобильный", "ms-settings:network-mobilehotspot"),
            new Page("Уведомления", "уведомления оповещения notifications", "ms-settings:notifications"),
            new Page("Фокусировка", "фокусировка не беспокоить focus quiet hours", "ms-settings:quiethours"),
            new Page("Ночной свет", "ночной свет night light", "ms-settings:nightlight"),
            new Page("Обновление Windows", "обновление обновления windows update", "ms-settings:windowsupdate"),
            new Page("Приложения и возможности", "приложения удаление программы apps uninstall", "ms-settings:appsfeatures"),
            new Page("Автозагрузка", "автозагрузка автозапуск startup", "ms-settings:startupapps"),
            new Page("Учётные записи", "учетные записи аккаунт пользователь account", "ms-settings:yourinfo"),
            new Page("Дата и время", "дата время часовой пояс date time clock", "ms-settings:dateandtime"),
            new Page("Язык и регион", "язык раскладка регион language keyboard", "ms-settings:regionlanguage"),
            new Page("Мышь", "мышь указатель mouse pointer", "ms-settings:mousetouchpad"),
            new Page("Персонализация", "персонализация тема темы фон цвета personalization theme", "ms-settings:personalization"),
            new Page("Конфиденциальность", "конфиденциальность камера микрофон privacy camera", "ms-settings:privacy"),
            new Page("Хранилище", "хранилище диск место очистка storage disk", "ms-settings:storagesense"),
            new Page("О системе", "о системе характеристики процессор about system", "ms-settings:about"),
            new Page("Диспетчер задач", "диспетчер задач процессы task manager", "taskmgr"),
            new Page("Панель управления", "панель управления control panel", "control"),
        };

        static readonly Regex NotSafe = new Regex(@"[^\p{L}\p{N} ._\-]");
        static readonly object gate = new object();
        static readonly Dictionary<string, List<SearchItem>> fileCache = new Dictionary<string, List<SearchItem>>();
        static readonly HashSet<string> busy = new HashSet<string>();

        static string Normalize(string q) { return (q ?? "").Trim().ToLowerInvariant(); }

        /// <summary>Match quality of a name against the query: 0 = no match, higher = better.</summary>
        static int Score(string text, string q)
        {
            if (string.IsNullOrEmpty(text) || q.Length == 0) return 0;
            string t = text.ToLowerInvariant();
            if (t == q) return 100;
            if (t.StartsWith(q, StringComparison.Ordinal)) return 80;
            int i = t.IndexOf(q, StringComparison.Ordinal);
            if (i <= 0) return 0;
            char before = t[i - 1];
            return (before == ' ' || before == '-' || before == '.' || before == '(' || before == '_') ? 60 : 30;
        }

        public static List<SearchItem> Apps(string query, List<AppEntry> apps, int max)
        {
            var scored = new List<KeyValuePair<int, SearchItem>>();
            string q = Normalize(query);
            if (q.Length == 0) return new List<SearchItem>();
            foreach (var a in apps)
            {
                int s = Score(a.Name, q);
                if (s > 0)
                    scored.Add(new KeyValuePair<int, SearchItem>(s, new SearchItem { Kind = SearchItem.KindApp, Title = a.Name, Sub = "Приложение", Target = a.Path }));
            }
            return Best(scored, max);
        }

        public static List<SearchItem> Pages(string query, int max)
        {
            var scored = new List<KeyValuePair<int, SearchItem>>();
            string q = Normalize(query);
            if (q.Length == 0) return new List<SearchItem>();
            foreach (var p in PageTable)
            {
                int s = Score(p.Title, q);
                if (s == 0 && p.Keys.IndexOf(q, StringComparison.Ordinal) >= 0) s = 20;
                if (s > 0) s += 5;   // a settings page ranks a little above an app with the same match
                if (s > 0)
                    scored.Add(new KeyValuePair<int, SearchItem>(s, new SearchItem { Kind = SearchItem.KindSetting, Title = p.Title, Sub = "Параметры Windows", Target = p.Target }));
            }
            return Best(scored, max);
        }

        public static SearchItem WebItem(string query)
        {
            string q = (query ?? "").Trim();
            return new SearchItem
            {
                Kind = SearchItem.KindWeb,
                Title = Loc.T("Искать в интернете: ") + q,
                Sub = "Откроется в браузере",
                Target = "https://www.bing.com/search?q=" + Uri.EscapeDataString(q)
            };
        }

        static List<SearchItem> Best(List<KeyValuePair<int, SearchItem>> scored, int max)
        {
            scored.Sort((x, y) => x.Key != y.Key ? y.Key.CompareTo(x.Key)
                                                 : string.Compare(x.Value.Title, y.Value.Title, StringComparison.CurrentCultureIgnoreCase));
            var res = new List<SearchItem>();
            foreach (var kv in scored)
            {
                if (res.Count >= max) break;
                kv.Value.Score = kv.Key;
                res.Add(kv.Value);
            }
            return res;
        }

        /// <summary>Starts a Windows Search query in the background, once per query. Results arrive via CachedFiles.</summary>
        public static void RequestFiles(string query)
        {
            string q = Normalize(query);
            if (q.Length < 2) return;
            lock (gate)
            {
                if (fileCache.ContainsKey(q) || busy.Contains(q)) return;
                busy.Add(q);
            }
            ThreadPool.QueueUserWorkItem(delegate
            {
                List<SearchItem> items;
                try { items = FileSearch(q, 2); }
                catch (Exception ex) { Program.Log("SEARCH", ex); items = new List<SearchItem>(); }
                lock (gate)
                {
                    if (fileCache.Count > 40) fileCache.Clear();
                    fileCache[q] = items;
                    busy.Remove(q);
                }
            });
        }

        /// <summary>File hits for the query, or null while the index is still being searched.</summary>
        public static List<SearchItem> CachedFiles(string query)
        {
            string q = Normalize(query);
            lock (gate)
            {
                List<SearchItem> items;
                return fileCache.TryGetValue(q, out items) ? items : null;
            }
        }

        static List<SearchItem> FileSearch(string query, int max)
        {
            var res = new List<SearchItem>();
            string term = NotSafe.Replace(query, "").Trim();
            if (term.Length < 2) return res;
            using (var c = new OleDbConnection("Provider=Search.CollatorDSO;Extended Properties='Application=Windows';"))
            {
                c.Open();
                string sql = "SELECT TOP " + (max * 4) + " System.ItemName, System.ItemPathDisplay FROM SystemIndex " +
                             "WHERE System.ItemName LIKE '%" + term.Replace("'", "''") + "%'";
                using (var cmd = new OleDbCommand(sql, c))
                {
                    cmd.CommandTimeout = 3;
                    using (var rd = cmd.ExecuteReader())
                    {
                        while (rd.Read() && res.Count < max)
                        {
                            string path = rd[1] as string;
                            if (string.IsNullOrEmpty(path) || Skip(path)) continue;
                            string name = rd[0] as string;
                            res.Add(new SearchItem
                            {
                                Kind = SearchItem.KindFile,
                                Title = string.IsNullOrEmpty(name) ? Path.GetFileName(path) : name,
                                Sub = path,
                                Target = path
                            });
                        }
                    }
                }
            }
            return res;
        }

        /// <summary>Leaves out shortcuts (apps are listed separately), system files and temp files.</summary>
        static bool Skip(string path)
        {
            string p = path.ToLowerInvariant();
            if (p.StartsWith(@"c:\windows\", StringComparison.Ordinal) || p.IndexOf(@"\appdata\local\temp\", StringComparison.Ordinal) >= 0) return true;
            string ext = Path.GetExtension(p);
            switch (ext)
            {
                case ".lnk": case ".dll": case ".sys": case ".mui": case ".pdb": case ".db": case ".log":
                case ".tmp": case ".dat": case ".etl": case ".nls": case ".cat": case ".manifest": case ".ini":
                    return true;
                default:
                    return false;
            }
        }
    }
}
