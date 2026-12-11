using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace MonakaLabo.BatchImporter
{
    /// <summary>unitypackage を並べて、まとめてインポートするウィンドウ。</summary>
    public class BatchImporterWindow : EditorWindow
    {
        [Serializable]
        class Entry
        {
            public string path;
            public bool enabled = true;
        }

        [SerializeField] List<Entry> entries = new List<Entry>();
        [SerializeField] string lastFolder = "";

        ReorderableList _list;
        Vector2 _scroll;

        [MenuItem("Tools/MonakaLabo/Batch Importer")]
        public static BatchImporterWindow Open()
        {
            var w = GetWindow<BatchImporterWindow>();
            w.titleContent = new GUIContent("Batch Importer");
            w.minSize = new Vector2(420, 300);
            return w;
        }

        void OnEnable() => BatchImportRunner.Changed += Repaint;

        double _nextRepaint;

        // 実行中は経過時間を進めるため、ときどき描き直す
        void Update()
        {
            if (!BatchImportRunner.Running || EditorApplication.timeSinceStartup < _nextRepaint) return;
            _nextRepaint = EditorApplication.timeSinceStartup + 0.2;
            Repaint();
        }
        void OnDisable() => BatchImportRunner.Changed -= Repaint;

        /// <summary>並べる。unitypackage でないもの、既に並んでいるものは飛ばす。足した数を返す。</summary>
        public int Add(IEnumerable<string> paths)
        {
            var added = 0;
            foreach (var raw in paths)
            {
                if (string.IsNullOrEmpty(raw)) continue;
                var p = Path.GetFullPath(raw).Replace('\\', '/');
                if (Directory.Exists(p))
                {
                    added += Add(Directory.GetFiles(p, "*.unitypackage", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.OrdinalIgnoreCase));
                    continue;
                }
                if (!p.EndsWith(".unitypackage", StringComparison.OrdinalIgnoreCase)) continue;
                if (entries.Any(e => string.Equals(e.path, p, StringComparison.OrdinalIgnoreCase))) continue;
                entries.Add(new Entry { path = p });
                added++;
            }
            return added;
        }

        public IReadOnlyList<string> CheckedPaths => entries.Where(e => e.enabled).Select(e => e.path).ToList();

        void OnGUI()
        {
            var running = BatchImportRunner.Running;
            // ウィンドウのどこにドロップしてもよい(リストなどに先に取られないよう、最初に受け取る)
            HandleDrop(new Rect(0, 0, position.width, position.height), running);

            JapaneseLabel.Draw("unitypackage やフォルダをドロップして並べ、上から順にまとめてインポートします。インポートの確認の画面は出ません(中身は全部インポートします)。", position.width);
            EditorGUILayout.Space(4);

            using (new EditorGUI.DisabledScope(running))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("ファイルを追加…"))
                    {
                        var f = EditorUtility.OpenFilePanel("unitypackage を選ぶ", lastFolder, "unitypackage");
                        if (!string.IsNullOrEmpty(f))
                        {
                            lastFolder = Path.GetDirectoryName(f);
                            Add(new[] { f });
                        }
                    }
                    if (GUILayout.Button("フォルダから追加…"))
                    {
                        var d = EditorUtility.OpenFolderPanel("unitypackage の入ったフォルダを選ぶ", lastFolder, "");
                        if (!string.IsNullOrEmpty(d))
                        {
                            lastFolder = d;
                            if (Add(new[] { d }) == 0) EditorUtility.DisplayDialog("Batch Importer", "このフォルダには、まだ並べていない unitypackage がありません。", "OK");
                        }
                    }
                    GUILayout.FlexibleSpace();
                    using (new EditorGUI.DisabledScope(entries.Count == 0))
                    {
                        if (GUILayout.Button("名前順", GUILayout.Width(60)))
                            entries = entries.OrderBy(e => Path.GetFileName(e.path), StringComparer.OrdinalIgnoreCase).ToList();
                        if (GUILayout.Button("全部外す", GUILayout.Width(70)) &&
                            EditorUtility.DisplayDialog("Batch Importer", "並べた unitypackage を全部リストから外しますか？(ファイルは消えません)", "外す", "キャンセル"))
                            entries.Clear();
                    }
                }

                _scroll = EditorGUILayout.BeginScrollView(_scroll, GUILayout.ExpandHeight(true));
                List().DoLayoutList();
                EditorGUILayout.EndScrollView();
            }

            EditorGUILayout.Space(4);
            using (new EditorGUILayout.HorizontalScope())
            {
                var count = entries.Count(e => e.enabled);
                if (running)
                {
                    var items = BatchImportRunner.Items;
                    var finished = items.Count(i => i.status != ImportStatus.Waiting && i.status != ImportStatus.Importing);
                    var now = items.FirstOrDefault(i => i.status == ImportStatus.Importing);
                    EditorGUILayout.LabelField($"インポート中… {finished} / {items.Count}  経過 {BatchImportRunner.FormatSeconds(BatchImportRunner.TotalSeconds)}" + (now != null ? $"  ({now.Name})" : ""));
                    if (GUILayout.Button("中止", GUILayout.Width(80), GUILayout.Height(26))) BatchImportRunner.Stop();
                }
                else
                {
                    var last = BatchImportRunner.TotalSeconds;
                    if (last >= 0) EditorGUILayout.LabelField($"前回: {BatchImportRunner.Items.Count(i => i.status == ImportStatus.Done)} 個、合計 {BatchImportRunner.FormatSeconds(last)}");
                    else GUILayout.FlexibleSpace();
                    using (new EditorGUI.DisabledScope(count == 0))
                    {
                        if (GUILayout.Button($"まとめてインポート({count} 個)", GUILayout.Width(220), GUILayout.Height(26))) StartImport();
                    }
                }
            }
        }

        void StartImport()
        {
            var paths = CheckedPaths;
            var bad = paths.Select(p => (p, why: BatchImportRunner.Check(p))).Where(x => x.why != null).ToList();
            var text = $"{paths.Count} 個の unitypackage を、上から順にインポートします。\n\n" +
                       "確認の画面は出ず、中身を全部インポートします。同じ場所にあるファイルは上書きされます。\n" +
                       "インポートの前に、プロジェクトのバックアップを取っておくと安心です。";
            if (bad.Count > 0) text += "\n\n次のものはインポートできないので飛ばします:\n" + string.Join("\n", bad.Select(b => $"・{Path.GetFileName(b.p)}: {b.why}"));
            if (!EditorUtility.DisplayDialog("Batch Importer", text, "インポートする", "キャンセル")) return;
            if (!UnityEditor.SceneManagement.EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            BatchImportRunner.Start(paths);
        }

        void HandleDrop(Rect area, bool running)
        {
            var e = Event.current;
            if (e.type != EventType.DragUpdated && e.type != EventType.DragPerform) return;
            if (!area.Contains(e.mousePosition)) return;
            var paths = DragAndDrop.paths ?? Array.Empty<string>();
            if (paths.Length == 0) return; // ファイルではないドラッグ(リストの並べ替えなど)は邪魔しない
            var ok = !running && paths.Any(p => Directory.Exists(p) || p.EndsWith(".unitypackage", StringComparison.OrdinalIgnoreCase));
            DragAndDrop.visualMode = ok ? DragAndDropVisualMode.Copy : DragAndDropVisualMode.Rejected;
            if (ok && e.type == EventType.DragPerform)
            {
                DragAndDrop.AcceptDrag();
                Add(paths);
                Repaint();
            }
            e.Use();
        }

        ReorderableList List()
        {
            if (_list != null && _list.list == entries) return _list;
            _list = new ReorderableList(entries, typeof(Entry), true, true, false, true)
            {
                drawHeaderCallback = r => EditorGUI.LabelField(r, entries.Count == 0 ? "unitypackage やフォルダを、ウィンドウのどこかにドロップ" : $"unitypackage({entries.Count} 個、上から順にインポート)"),
                drawNoneElementCallback = r => EditorGUI.LabelField(r, "まだ何も並んでいません(ウィンドウにドロップして並べます)", EditorStyles.centeredGreyMiniLabel),
                elementHeight = EditorGUIUtility.singleLineHeight + 4,
                drawElementCallback = DrawEntry,
            };
            return _list;
        }

        void DrawEntry(Rect r, int index, bool active, bool focused)
        {
            var e = entries[index];
            r.y += 2;
            r.height = EditorGUIUtility.singleLineHeight;
            e.enabled = EditorGUI.Toggle(new Rect(r.x, r.y, 18, r.height), e.enabled);

            var result = BatchImportRunner.ResultOf(e.path);
            var statusWidth = result != null ? 150 : 0;
            var name = Path.GetFileName(e.path);
            var exists = File.Exists(e.path);
            var size = exists ? $"  {new FileInfo(e.path).Length / 1048576.0:0.0} MB" : "  (見つかりません)";
            using (new EditorGUI.DisabledScope(!e.enabled))
            {
                EditorGUI.LabelField(new Rect(r.x + 20, r.y, r.width - 20 - statusWidth, r.height), new GUIContent($"{index + 1}. {name}{size}", e.path));
            }
            if (result != null)
            {
                var (label, color) = Status(result.status);
                var old = GUI.color;
                GUI.color = color;
                var time = BatchImportRunner.FormatSeconds(BatchImportRunner.SecondsOf(result));
                if (time.Length > 0) label += $"  {time}";
                EditorGUI.LabelField(new Rect(r.xMax - statusWidth, r.y, statusWidth, r.height), new GUIContent(label, result.message), EditorStyles.miniBoldLabel);
                GUI.color = old;
            }
        }

        static (string, Color) Status(ImportStatus s)
        {
            switch (s)
            {
                case ImportStatus.Waiting: return ("待機中", Color.white);
                case ImportStatus.Importing: return ("インポート中…", new Color(0.6f, 0.8f, 1f));
                case ImportStatus.Done: return ("完了", new Color(0.5f, 1f, 0.5f));
                case ImportStatus.Failed: return ("失敗", new Color(1f, 0.5f, 0.5f));
                default: return ("インポートせず", new Color(1f, 0.85f, 0.4f));
            }
        }
    }
}
