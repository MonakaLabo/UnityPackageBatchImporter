using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace MonakaLabo.BatchImporter
{
    static class JapaneseLabel
    {
        // ---------- 日本語の折り返し ----------
        // Unity の折り返しは空白でしか改行しないので、日本語の文は「英単語の後の空白」で行が途切れたり、
        // 空白を無くすと英単語の途中で切れたりする。ここでは自分で折り返す:
        // 日本語の文字の間ではどこでも改行でき、英単語(英数字の続き)は途中で切らない。行頭に「、。」)」などを置かない。

        static readonly Dictionary<(string, float, int), string> _wrapped = new Dictionary<(string, float, int), string>();
        const string NoLineStart = "、。,.)）」』】・ー！？!?:：";

        /// <summary>text を width に収まるよう、改行を入れて返す。</summary>
        public static string WrapJapanese(string text, GUIStyle style, float width)
        {
            if (string.IsNullOrEmpty(text) || width <= 20) return text;
            var key = (text, Mathf.Round(width), style.fontSize);
            if (_wrapped.TryGetValue(key, out var done)) return done;

            // 区切り: 英数字の続き(と後ろの空白)は 1 つ、それ以外は 1 文字ずつ
            var units = new List<string>();
            for (var i = 0; i < text.Length;)
            {
                var c = text[i];
                if (c < 128 && (char.IsLetterOrDigit(c) || c == '_' || c == '.' || c == '-' || c == '/'))
                {
                    var start = i;
                    while (i < text.Length && text[i] < 128 && (char.IsLetterOrDigit(text[i]) || "_.-/".IndexOf(text[i]) >= 0)) i++;
                    units.Add(text.Substring(start, i - start));
                }
                else units.Add(text[i++].ToString());
            }

            var sb = new System.Text.StringBuilder();
            var line = new System.Text.StringBuilder();
            float Width(string s) => style.CalcSize(new GUIContent(s)).x - style.padding.horizontal;
            foreach (var u in units)
            {
                if (u == "\n")
                {
                    sb.Append(line).Append('\n');
                    line.Clear();
                    continue;
                }
                if (line.Length > 0 && Width(line + u) > width && NoLineStart.IndexOf(u[0]) < 0)
                {
                    sb.Append(line.ToString().TrimEnd()).Append('\n');
                    line.Clear();
                    if (u == " ") continue;
                }
                line.Append(u);
            }
            sb.Append(line);
            var result = sb.ToString();
            if (_wrapped.Count > 500) _wrapped.Clear();
            _wrapped[key] = result;
            return result;
        }

        /// <summary>日本語の文を、幅 width で折り返して表示する。</summary>
        public static void Draw(string text, float width)
        {
            var style = EditorStyles.label;
            var wrapped = WrapJapanese(text, style, width - style.padding.horizontal - 8);
            var noWrap = new GUIStyle(style) { wordWrap = false };
            var r = GUILayoutUtility.GetRect(new GUIContent(wrapped), noWrap, GUILayout.ExpandWidth(true), GUILayout.MinWidth(0));
            if (Event.current.type == EventType.Repaint) noWrap.Draw(r, new GUIContent(wrapped), false, false, false, false);
        }
    }
}
