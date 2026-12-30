using System;
using System.Collections.Generic;
using System.Linq;

namespace ChatGPTAutoResume
{
    /// <summary>ChatGPTの画面を1回読み取った結果。メモリ上だけで使い、保存しない。</summary>
    internal sealed class ChatSnapshot
    {
        /// <summary>会話を照合するときに使う、末尾からの文章の数。</summary>
        public const int MarkCount = 30;

        /// <summary>入力欄が見つかったか。</summary>
        public bool HasComposer { get; set; }

        /// <summary>入力欄の下書き。空なら ""、読み取れなければ null。</summary>
        public string? Draft { get; set; }

        /// <summary>会話欄の文章（サイドバー、入力欄、上限の表示を除く）。</summary>
        public IReadOnlyList<string> Conversation { get; set; } = Array.Empty<string>();

        /// <summary>上限を知らせる文章。なければ null。</summary>
        public string? Limit { get; set; }

        /// <summary>上限の表示より後に、会話がほとんど続いていないか。</summary>
        public bool LimitIsLatest { get; set; }

        public IReadOnlyList<string> Marks => Conversation.Skip(Math.Max(0, Conversation.Count - MarkCount)).ToArray();

        public static string Shorten(string text) => text.Length > 60 ? text.Substring(0, 60) + "…" : text;

        /// <summary>
        /// 待つ前と同じチャットが開いているか。どのチャットにも出る短い表示（「コマンド実行済み」など）に
        /// 左右されないよう、一致した文章の文字数の割合で判断する。
        /// </summary>
        public static bool IsSameChat(IReadOnlyList<string> marks, IReadOnlyList<string> conversation)
        {
            var before = new HashSet<string>(marks);
            var current = new HashSet<string>(conversation);
            var total = before.Sum(text => text.Length);
            return total > 0 && before.Where(current.Contains).Sum(text => text.Length) >= total * 0.6;
        }

        /// <summary>待っている間に、使用者が自分で会話を進めたか。</summary>
        public static bool HasProgressed(IReadOnlyList<string> marks, IReadOnlyList<string> conversation)
        {
            var known = new HashSet<string>(marks);
            var last = -1;
            for (var i = 0; i < conversation.Count; i++)
            {
                if (known.Contains(conversation[i]))
                {
                    last = i;
                }
            }

            return last >= 0 && conversation.Count - last - 1 >= 3;
        }
    }
}
