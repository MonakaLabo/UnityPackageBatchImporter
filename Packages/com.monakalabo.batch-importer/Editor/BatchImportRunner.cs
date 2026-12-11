using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace MonakaLabo.BatchImporter
{
    public enum ImportStatus { Waiting, Importing, Done, Failed, Skipped }

    [Serializable]
    public class ImportItem
    {
        public string path;
        public ImportStatus status;
        public string message;
        /// <summary>インポートを始めた時刻(EditorApplication.timeSinceStartup)。</summary>
        public double startedAt = -1;
        /// <summary>かかった秒数(後のコンパイルとアセットの読み込みを含む)。まだなら -1。</summary>
        public double seconds = -1;

        public string Name => Path.GetFileNameWithoutExtension(path);
    }

    /// <summary>
    /// unitypackage を確認の画面なしで 1 つずつ順に読み込む。
    /// スクリプトの入ったパッケージを読み込むと、コンパイルで static な値が消えるので、状態は SessionState に置く。
    /// 次のパッケージは、コンパイルとアセットの読み込みが終わってから読み込む
    /// (前のパッケージのスクリプトを使うアセットが、正しく読み込まれるように)。
    /// </summary>
    [InitializeOnLoad]
    public static class BatchImportRunner
    {
        const string Key = "MonakaLabo.BatchImporter.State";

        [Serializable]
        class State
        {
            public List<ImportItem> items = new List<ImportItem>();
            public bool running;
            public bool stopRequested;
            /// <summary>読み込み中のパッケージの番号(なければ -1)。</summary>
            public int current = -1;
            /// <summary>読み込み中にスクリプトの再読み込みがあった。終わりの知らせが失われたかもしれない。</summary>
            public bool reloaded;
            public bool showDialog = true;
            /// <summary>かかった時間を測っているパッケージの番号(なければ -1)。インポートの後のコンパイルが終わるまで測る。</summary>
            public int lap = -1;
            public double startedAt;
            /// <summary>全体でかかった秒数。終わるまでは -1。</summary>
            public double totalSeconds = -1;
        }

        static State _state;

        /// <summary>全部終わったとき(中止したときも)に呼ばれる。</summary>
        public static event Action<IReadOnlyList<ImportItem>> Finished;
        public static event Action Changed;

        static BatchImportRunner()
        {
            AssetDatabase.importPackageCompleted += name => OnEnd(name, ImportStatus.Done, null);
            AssetDatabase.importPackageFailed += (name, error) => OnEnd(name, ImportStatus.Failed, error);
            AssetDatabase.importPackageCancelled += name => OnEnd(name, ImportStatus.Skipped, "キャンセルされました");
            EditorApplication.update += Pump;
            if (S.running && S.current >= 0)
            {
                S.reloaded = true;
                Save();
            }
        }

        static State S
        {
            get
            {
                if (_state != null) return _state;
                var json = SessionState.GetString(Key, "");
                _state = string.IsNullOrEmpty(json) ? new State() : JsonUtility.FromJson<State>(json);
                return _state;
            }
        }

        static void Save()
        {
            SessionState.SetString(Key, JsonUtility.ToJson(S));
            Changed?.Invoke();
        }

        public static bool Running => S.running;
        public static IReadOnlyList<ImportItem> Items => S.items;

        /// <summary>全体の経過秒数(実行中は今まで、終わったら合計)。まだ実行していなければ -1。</summary>
        public static double TotalSeconds => S.running ? EditorApplication.timeSinceStartup - S.startedAt : S.totalSeconds;

        /// <summary>そのパッケージの経過秒数(測っている途中なら今まで)。測っていなければ -1。</summary>
        public static double SecondsOf(ImportItem item)
        {
            if (item.seconds >= 0) return item.seconds;
            return item.startedAt >= 0 ? EditorApplication.timeSinceStartup - item.startedAt : -1;
        }

        /// <summary>秒数を「12.3秒」「1分05秒」の形にする。</summary>
        public static string FormatSeconds(double seconds)
        {
            if (seconds < 0) return "";
            if (seconds < 60) return $"{seconds:0.0}秒";
            var t = TimeSpan.FromSeconds(seconds);
            return t.TotalHours >= 1 ? $"{(int)t.TotalHours}時間{t.Minutes:00}分{t.Seconds:00}秒" : $"{t.Minutes}分{t.Seconds:00}秒";
        }

        /// <summary>前の実行の結果。path ごと(同じ path が並んでいれば最後のもの)。</summary>
        public static ImportItem ResultOf(string path) => S.items.LastOrDefault(i => i.path == path);

        /// <summary>paths を順に読み込み始める。読み込み中なら何もしない。</summary>
        public static bool Start(IEnumerable<string> paths, bool showDialog = true)
        {
            if (S.running) return false;
            _state = new State
            {
                items = paths.Select(p => new ImportItem { path = p, status = ImportStatus.Waiting }).ToList(),
                running = true,
                showDialog = showDialog,
                startedAt = EditorApplication.timeSinceStartup,
            };
            Save();
            return true;
        }

        /// <summary>今のパッケージが終わったら止める(読み込み中のものは止められない)。</summary>
        public static void Stop()
        {
            if (!S.running) return;
            S.stopRequested = true;
            Save();
        }

        static void OnEnd(string packageName, ImportStatus status, string message)
        {
            var s = S;
            if (!s.running || s.current < 0) return;
            var item = s.items[s.current];
            if (item.status != ImportStatus.Importing || item.Name != packageName) return;
            item.status = status;
            item.message = message;
            s.current = -1;
            Save();
        }

        static void Pump()
        {
            var s = S;
            if (!s.running) return;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;

            if (s.current >= 0)
            {
                // 終わりの知らせを待つ。スクリプトの再読み込みを挟んで知らせが失われたときは、終わったと見做す
                if (!s.reloaded) return;
                var item = s.items[s.current];
                if (item.status == ImportStatus.Importing)
                {
                    item.status = ImportStatus.Done;
                    item.message = "終わりの知らせが来なかったので、終わったと見做しました";
                }
                s.current = -1;
                Save();
                return;
            }

            // 前のパッケージは、インポートの後のコンパイルとアセットの読み込みが終わった今、終わったとする
            if (s.lap >= 0)
            {
                var lapItem = s.items[s.lap];
                lapItem.seconds = EditorApplication.timeSinceStartup - lapItem.startedAt;
                s.lap = -1;
                Save();
            }

            var next = s.items.FindIndex(i => i.status == ImportStatus.Waiting);
            if (next < 0 || s.stopRequested)
            {
                foreach (var i in s.items.Where(i => i.status == ImportStatus.Waiting))
                {
                    i.status = ImportStatus.Skipped;
                    i.message = "中止しました";
                }
                s.running = false;
                s.stopRequested = false;
                s.totalSeconds = EditorApplication.timeSinceStartup - s.startedAt;
                Save();
                Report(s);
                return;
            }

            var it = s.items[next];
            var problem = Check(it.path);
            if (problem != null)
            {
                it.status = ImportStatus.Failed;
                it.message = problem;
                Save();
                return;
            }

            it.status = ImportStatus.Importing;
            it.startedAt = EditorApplication.timeSinceStartup;
            s.current = next;
            s.lap = next;
            s.reloaded = false;
            Save();
            try
            {
                AssetDatabase.ImportPackage(it.path, false);
            }
            catch (Exception e)
            {
                it.status = ImportStatus.Failed;
                it.message = e.Message;
                it.startedAt = -1;
                s.current = -1;
                s.lap = -1;
                Save();
            }
        }

        /// <summary>読み込めないファイルなら理由を返す。壊れたファイルを渡すと Unity がダイアログを出して止まるので、先に調べる。</summary>
        public static string Check(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return "ファイルが見つかりません";
            if (!path.EndsWith(".unitypackage", StringComparison.OrdinalIgnoreCase)) return "unitypackage ではありません";
            try
            {
                using (var f = File.OpenRead(path))
                {
                    // unitypackage は gzip 圧縮した tar
                    if (f.ReadByte() != 0x1F || f.ReadByte() != 0x8B) return "unitypackage の形式ではありません(壊れている可能性があります)";
                }
            }
            catch (Exception e)
            {
                return $"ファイルを開けません: {e.Message}";
            }
            return null;
        }

        static void Report(State s)
        {
            var done = s.items.Count(i => i.status == ImportStatus.Done);
            var failed = s.items.Where(i => i.status == ImportStatus.Failed).ToList();
            var skipped = s.items.Count(i => i.status == ImportStatus.Skipped);
            var text = $"{done} 個をインポートしました。かかった時間: {FormatSeconds(s.totalSeconds)}";
            var timed = s.items.Where(i => i.seconds >= 0).ToList();
            if (timed.Count > 0)
            {
                const int max = 15;
                text += "\n\n" + string.Join("\n", timed.Take(max).Select(i => $"・{i.Name}: {FormatSeconds(i.seconds)}"));
                if (timed.Count > max) text += $"\n…ほか {timed.Count - max} 個";
            }
            if (failed.Count > 0) text += $"\n\n失敗: {failed.Count} 個\n" + string.Join("\n", failed.Select(f => $"・{f.Name}: {f.message}"));
            if (skipped > 0) text += $"\n\nインポートしなかったもの: {skipped} 個";
            Debug.Log($"[Batch Importer] {text}");
            Finished?.Invoke(s.items);
            if (s.showDialog) EditorUtility.DisplayDialog("Batch Importer", text, "OK");
        }
    }
}
