using System;
using System.Collections.Generic;

namespace ChatGPTAutoResume
{
    internal enum SendStatus
    {
        /// <summary>送信し、入力欄が空に戻ったことを確認した。</summary>
        Sent,

        /// <summary>まだ送れない。何も送っていないので、後でやり直せる。</summary>
        NotReady,

        /// <summary>使用者が先に会話を進めていたため、送る必要がない。</summary>
        AlreadyResumed,

        /// <summary>送信できたか確認できない。二重送信を避けるため、やり直さない。</summary>
        Failed,
    }

    internal readonly struct SendResult
    {
        public SendResult(SendStatus status, string detail = "")
        {
            Status = status;
            Detail = detail;
        }

        public SendStatus Status { get; }

        public string Detail { get; }
    }

    internal interface IChatApp
    {
        /// <summary>画面を読む。ウィンドウがないか、最小化されていれば null。</summary>
        ChatSnapshot? Read();

        SendResult Send(string message, IReadOnlyList<string> marks);
    }

    /// <summary>上限の検出、回復までの待機、再開の依頼を進める。</summary>
    internal sealed class ResumeMonitor
    {
        /// <summary>1回の起動で自動送信する最大回数。</summary>
        public const int MaxResumes = 3;

        /// <summary>表示された回復時刻から余分に待つ時間。</summary>
        public static readonly TimeSpan Margin = TimeSpan.FromMinutes(2);

        /// <summary>回復時刻が表示されないときに、検出から待つ時間。</summary>
        public static readonly TimeSpan UnknownWait = TimeSpan.FromHours(5) + Margin;

        private readonly IChatApp _app;
        private readonly string _message;
        private readonly Action<string> _log;
        private readonly TimeSpan _margin;
        private readonly HashSet<string> _handled = new HashSet<string>();
        private IReadOnlyList<string> _marks = Array.Empty<string>();
        private string? _limit;
        private string? _lastLog;
        private bool _manual;

        public ResumeMonitor(IChatApp app, string message, Action<string> log, TimeSpan? margin = null)
        {
            _app = app;
            _message = message;
            _log = log;
            _margin = margin ?? Margin;
        }

        /// <summary>送信する時刻。上限を検出していなければ null。</summary>
        public DateTime? Due { get; private set; }

        public int SentCount { get; private set; }

        public bool Finished { get; private set; }

        /// <summary>時刻を指定して予約する。開いているチャットを読み取れなければ false。</summary>
        public bool Schedule(DateTime at)
        {
            var snapshot = _app.Read();
            if (snapshot == null || !snapshot.HasComposer || snapshot.Marks.Count == 0)
            {
                Log("開いているチャットを読み取れないため、予約できません。続けたいチャットを開いてから、もう一度開始してください。");
                Finished = true;
                return false;
            }

            _manual = true;
            _marks = snapshot.Marks;
            Due = at;
            Log($"{at:M/d HH:mm} に、今開いているチャットへ送ります。");
            return true;
        }

        public void Tick(DateTime now)
        {
            if (Finished)
            {
                return;
            }

            if (Due == null)
            {
                Watch(now);
            }
            else if (now >= Due)
            {
                Resume();
            }
        }

        private void Watch(DateTime now)
        {
            var snapshot = _app.Read();
            if (snapshot == null)
            {
                LogOnce("ChatGPTのウィンドウが表示されるのを待っています。最小化中は上限を検出できません。");
                return;
            }

            if (snapshot.Limit == null)
            {
                LogOnce("監視中です。上限の表示はありません。");
                return;
            }

            var reset = LimitText.ParseReset(snapshot.Limit, now);
            if (reset == null && !snapshot.LimitIsLatest)
            {
                // 時刻のない古い表示。次に同じ文章が末尾へ出たら、新しい上限として扱う。
                _handled.Remove(snapshot.Limit);
                LogOnce("監視中です。上限の表示はありません。");
                return;
            }

            if (_handled.Contains(snapshot.Limit))
            {
                return;
            }

            if (reset < now)
            {
                _handled.Add(snapshot.Limit);
                Log($"表示されている回復時刻（{reset:M/d HH:mm}）は過ぎています。古い表示とみなし、送りません。");
                return;
            }

            if (!snapshot.HasComposer || snapshot.Marks.Count == 0)
            {
                LogOnce("上限の表示はありますが、会話を読み取れません。もう一度確認します。");
                return;
            }

            _limit = snapshot.Limit;
            _marks = snapshot.Marks;
            Due = reset + _margin ?? now + UnknownWait;
            Log(reset == null
                ? $"上限を検出しました。回復時刻の表示がないため、5時間後の {Due:M/d HH:mm} に再開します。"
                : $"上限を検出しました。{Due:M/d HH:mm} に再開します。");
            if (!string.IsNullOrEmpty(snapshot.Draft))
            {
                Log($"注意: 入力欄に「{ChatSnapshot.Shorten(snapshot.Draft!)}」があるため、このままでは送れません。" +
                    "空にしてください。案内文なら、停止してから「画面を確認」で登録してください。");
            }
        }

        private void Resume()
        {
            var result = _app.Send(_message, _marks);
            switch (result.Status)
            {
                case SendStatus.NotReady:
                    LogOnce("待機中: " + result.Detail);
                    return;
                case SendStatus.Failed:
                    Log("停止しました: " + result.Detail);
                    Finished = true;
                    return;
                case SendStatus.AlreadyResumed:
                    Log("会話がすでに進んでいるため、送りませんでした。");
                    break;
                default:
                    SentCount++;
                    Log($"続きの依頼を送りました（{SentCount}回目）。");
                    break;
            }

            if (_limit != null)
            {
                _handled.Add(_limit);
            }

            Due = null;
            _limit = null;
            if (_manual || SentCount >= MaxResumes)
            {
                Finished = true;
                Log(_manual ? "予約した送信が終わりました。" : $"{MaxResumes}回送ったため、監視を終わります。");
            }
        }

        private void Log(string text)
        {
            _lastLog = text;
            _log(text);
        }

        private void LogOnce(string text)
        {
            if (text != _lastLog)
            {
                Log(text);
            }
        }
    }
}
