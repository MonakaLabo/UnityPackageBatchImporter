#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MonakaLabo.BatchImporter;
using UnityEditor;
using UnityEngine;

// テスト用プロジェクトに置く。Temp/bi_run_test を作ると始まり、Temp/bi_test_result.txt に結果を書く。
// スクリプトの入ったパッケージで再読み込みが起きるので、段階は SessionState に置く。
[InitializeOnLoad]
static class BatchImporterTest
{
    const string Trigger = "Temp/bi_run_test";
    const string Result = "Temp/bi_test_result.txt";
    const string Phase = "BatchImporterTest.Phase";
    const string Root = "Assets/_BatchImporterTest";
    const string Out = "Temp/bi_packages";
    static double _next;

    static BatchImporterTest()
    {
        EditorApplication.update += Tick;
    }

    static void Tick()
    {
        if (EditorApplication.timeSinceStartup < _next) return;
        _next = EditorApplication.timeSinceStartup + 1.0;
        var phase = SessionState.GetString(Phase, "");
        if (phase == "" && File.Exists(Trigger))
        {
            File.Delete(Trigger);
            Prepare();
            SessionState.SetString(Phase, "running");
            return;
        }
        if (phase == "running" && !BatchImportRunner.Running && !EditorApplication.isCompiling && !EditorApplication.isUpdating)
        {
            SessionState.SetString(Phase, "");
            Verify();
        }
    }

    static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, text);
    }

    static void Prepare()
    {
        if (AssetDatabase.IsValidFolder(Root)) AssetDatabase.DeleteAsset(Root);
        Directory.CreateDirectory(Out);
        foreach (var f in Directory.GetFiles(Out)) File.Delete(f);

        Write($"{Root}/A/a.txt", "A");
        Write($"{Root}/B/BatchImporterTestB.cs", "public class BatchImporterTestB : UnityEngine.MonoBehaviour {}\n");
        Write($"{Root}/C/c.txt", "C1");
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        AssetDatabase.ExportPackage($"{Root}/A", $"{Out}/A.unitypackage", ExportPackageOptions.Recurse);
        AssetDatabase.ExportPackage($"{Root}/B", $"{Out}/B.unitypackage", ExportPackageOptions.Recurse);
        AssetDatabase.ExportPackage($"{Root}/C", $"{Out}/C.unitypackage", ExportPackageOptions.Recurse);
        File.WriteAllText($"{Out}/Bad.unitypackage", "not a package");
        // C は上書きされることを確かめる(中身を変えておく)。A・B は消しておく
        AssetDatabase.DeleteAsset($"{Root}/A");
        AssetDatabase.DeleteAsset($"{Root}/B");
        File.WriteAllText($"{Root}/C/c.txt", "changed");
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

        // ウィンドウに並べる(フォルダを渡すと名前順に入る)
        var w = ScriptableObject.CreateInstance<BatchImporterWindow>();
        var added = w.Add(new[] { Out });
        var addedAgain = w.Add(new[] { $"{Out}/A.unitypackage", $"{Out}/a.txt" });
        var order = string.Join(",", w.CheckedPaths.Select(Path.GetFileNameWithoutExtension));
        Object.DestroyImmediate(w);
        File.WriteAllText(Result + ".pre", $"{added}|{addedAgain}|{order}");

        var full = Path.GetFullPath(Out).Replace('\\', '/');
        BatchImportRunner.Start(new[] { "A", "Bad", "B", "C", "Missing" }.Select(n => $"{full}/{n}.unitypackage"), showDialog: false);
    }

    static void Verify()
    {
        var lines = new List<string>();
        var ok = true;
        void Check(bool c, string what)
        {
            lines.Add($"{(c ? "PASS" : "FAIL")} {what}");
            ok &= c;
        }

        var pre = File.ReadAllText(Result + ".pre").Split('|');
        Check(pre[0] == "4" && pre[1] == "0" && pre[2] == "A,B,Bad,C", $"window: a folder adds its packages by name, duplicates and non-packages are skipped ({string.Join(" / ", pre)})");

        var items = BatchImportRunner.Items;
        string St(string n) { var i = items.First(x => x.Name == n); return $"{i.status}{(i.message != null ? ":" + i.message : "")}"; }
        Check(items.Select(i => i.Name).SequenceEqual(new[] { "A", "Bad", "B", "C", "Missing" }), "runner: keeps the order");
        Check(items.First(i => i.Name == "A").status == ImportStatus.Done && File.Exists($"{Root}/A/a.txt"), $"A is imported ({St("A")})");
        Check(items.First(i => i.Name == "Bad").status == ImportStatus.Failed, $"a broken file fails without importing ({St("Bad")})");
        Check(items.First(i => i.Name == "B").status == ImportStatus.Done && System.Type.GetType("BatchImporterTestB, Assembly-CSharp") != null, $"B (a script) is imported and compiled ({St("B")})");
        Check(items.First(i => i.Name == "C").status == ImportStatus.Done && File.ReadAllText($"{Root}/C/c.txt") == "C1", $"C overwrites the changed file ({St("C")})");
        Check(items.First(i => i.Name == "Missing").status == ImportStatus.Failed, $"a missing file fails ({St("Missing")})");

        var done = items.Where(i => i.status == ImportStatus.Done).ToList();
        var laps = string.Join(", ", items.Select(i => $"{i.Name}={BatchImportRunner.FormatSeconds(i.seconds)}"));
        Check(done.All(i => i.seconds > 0) && items.Where(i => i.status == ImportStatus.Failed).All(i => i.seconds < 0),
            $"time: each imported package has its own time, failed ones have none ({laps})");
        Check(BatchImportRunner.TotalSeconds >= done.Sum(i => i.seconds) && !BatchImportRunner.Running,
            $"time: the total covers every package (total {BatchImportRunner.FormatSeconds(BatchImportRunner.TotalSeconds)})");
        var b = items.First(i => i.Name == "B");
        Check(b.seconds > items.First(i => i.Name == "A").seconds, "time: a package with a script includes its compile time");
        Check(BatchImportRunner.FormatSeconds(12.34) == "12.3秒" && BatchImportRunner.FormatSeconds(65) == "1分05秒" && BatchImportRunner.FormatSeconds(3725) == "1時間02分05秒" && BatchImportRunner.FormatSeconds(-1) == "",
            "time: format");

        AssetDatabase.DeleteAsset(Root);
        File.WriteAllText(Result, (ok ? "RESULT OK" : "RESULT FAIL") + "\n" + string.Join("\n", lines) + "\n");
    }
}
#endif
