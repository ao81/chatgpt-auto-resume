using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace ChatGPTAutoResume.Tests
{
    public class ResumeMonitorTests
    {
        private const string Limit = "You've hit your usage limit. Try again at 9:30 PM.";
        private const string LimitWithoutTime = "You've hit your limit. Please try again later.";

        private readonly FakeApp _app = new FakeApp();
        private readonly List<string> _log = new List<string>();
        private readonly ResumeMonitor _monitor;
        private DateTime _now = new DateTime(2026, 12, 31, 20, 0, 0);

        public ResumeMonitorTests() => _monitor = new ResumeMonitor(_app, "続き", _log.Add);

        [Fact]
        public void 回復時刻の2分後に1回だけ送る()
        {
            _app.Limit = Limit;
            RunUntil(new DateTime(2026, 12, 31, 21, 31, 0));
            Assert.Empty(_app.SentAt);

            RunUntil(new DateTime(2027, 1, 1, 8, 0, 0));
            Assert.Equal(new[] { new DateTime(2026, 12, 31, 21, 32, 0) }, _app.SentAt);
        }

        [Fact]
        public void 時刻の表示がなければ5時間待つ()
        {
            _app.Limit = LimitWithoutTime;
            _app.AfterSend = () => _app.LimitIsLatest = false;
            RunUntil(new DateTime(2027, 1, 1, 12, 0, 0));
            Assert.Equal(new[] { new DateTime(2027, 1, 1, 1, 2, 0) }, _app.SentAt);
        }

        [Fact]
        public void 時刻のない同じ文章が再び出たら新しい上限として扱う()
        {
            _app.Limit = LimitWithoutTime;
            _app.AfterSend = () => _app.LimitIsLatest = false;
            RunUntil(new DateTime(2027, 1, 1, 2, 0, 0));
            _app.LimitIsLatest = true;
            RunUntil(new DateTime(2027, 1, 1, 8, 0, 0));
            Assert.Equal(2, _app.SentAt.Count);
        }

        [Fact]
        public void 会話の途中にある時刻のない表示は無視する()
        {
            _app.Limit = LimitWithoutTime;
            _app.LimitIsLatest = false;
            RunUntil(new DateTime(2027, 1, 1, 12, 0, 0));
            Assert.Empty(_app.SentAt);
        }

        [Fact]
        public void 過ぎた回復時刻では送らない()
        {
            _app.Limit = "You've hit your usage limit. Try again at 1:03 PM.";
            RunUntil(new DateTime(2027, 1, 1, 12, 0, 0));
            Assert.Empty(_app.SentAt);
        }

        [Fact]
        public void 送れない間は待ち送れるようになったら1回送る()
        {
            _app.Limit = Limit;
            _app.Result = SendStatus.NotReady;
            RunUntil(new DateTime(2026, 12, 31, 23, 0, 0));
            Assert.Empty(_app.SentAt);

            _app.Result = SendStatus.Sent;
            RunUntil(new DateTime(2027, 1, 1, 3, 0, 0));
            Assert.Single(_app.SentAt);
        }

        [Theory]
        [InlineData(SendStatus.Failed, true)]
        [InlineData(SendStatus.AlreadyResumed, false)]
        public void 送信に失敗したか会話が進んでいれば再送しない(object status, bool finished)
        {
            _app.Limit = Limit;
            _app.Result = (SendStatus)status;
            RunUntil(new DateTime(2027, 1, 1, 3, 0, 0));
            Assert.Equal(1, _app.Attempts);
            Assert.Equal(finished, _monitor.Finished);
        }

        [Fact]
        public void 上限に3回当たったら監視を終える()
        {
            _app.Limit = "You've hit your limit. Try again at 9:00 PM.";
            _app.AfterSend = () => _app.Limit = $"You've hit your limit. Try again at {_now.AddHours(2):H:mm}.";
            RunUntil(new DateTime(2027, 1, 1, 19, 0, 0));
            Assert.Equal(ResumeMonitor.MaxResumes, _app.SentAt.Count);
            Assert.True(_monitor.Finished);
        }

        [Fact]
        public void 指定した時刻に1回送って終わる()
        {
            Assert.True(_monitor.Schedule(new DateTime(2026, 12, 31, 21, 10, 0)));
            RunUntil(new DateTime(2027, 1, 1, 3, 0, 0));
            Assert.Equal(new[] { new DateTime(2026, 12, 31, 21, 10, 0) }, _app.SentAt);
            Assert.True(_monitor.Finished);
        }

        [Fact]
        public void チャットを読み取れなければ予約しない()
        {
            _app.Visible = false;
            Assert.False(_monitor.Schedule(new DateTime(2026, 12, 31, 21, 10, 0)));
            Assert.True(_monitor.Finished);
        }

        [Fact]
        public void 同じ状態の記録は繰り返さない()
        {
            RunUntil(new DateTime(2026, 12, 31, 23, 0, 0));
            Assert.Single(_log);
        }

        [Fact]
        public void 同じチャットかどうかを見分ける()
        {
            var marks = Enumerable.Range(1, 10).Select(i => $"文章{i}").ToArray();
            Assert.True(ChatSnapshot.IsSameChat(marks, marks.Concat(new[] { "新しい文章" }).ToArray()));
            Assert.False(ChatSnapshot.IsSameChat(marks, new[] { "文章1", "別の文章" }));
            Assert.False(ChatSnapshot.IsSameChat(Array.Empty<string>(), marks));

            // 会話が短く、どのチャットにも出る表示のほうが多い場合
            var shortChat = new[] { "コマンド実行済み", "最新の応答", "GitHubのdocsへ検討の成果をプッシュしてください。" };
            Assert.False(ChatSnapshot.IsSameChat(shortChat, new[] { "コマンド実行済み", "最新の応答", "旅行の計画を立ててください。" }));
            Assert.True(ChatSnapshot.IsSameChat(shortChat, shortChat.Skip(1).ToArray()));

            Assert.False(ChatSnapshot.HasProgressed(marks, marks));
            Assert.True(ChatSnapshot.HasProgressed(marks, marks.Concat(new[] { "a", "b", "c" }).ToArray()));
        }

        private void RunUntil(DateTime end)
        {
            for (; _now < end; _now = _now.AddMinutes(1))
            {
                _app.Now = _now;
                _monitor.Tick(_now);
            }
        }

        private sealed class FakeApp : IChatApp
        {
            public DateTime Now { get; set; }

            public bool Visible { get; set; } = true;

            public string? Limit { get; set; }

            public bool LimitIsLatest { get; set; } = true;

            public SendStatus Result { get; set; } = SendStatus.Sent;

            public Action? AfterSend { get; set; }

            public int Attempts { get; private set; }

            public List<DateTime> SentAt { get; } = new List<DateTime>();

            public ChatSnapshot? Read() => !Visible
                ? null
                : new ChatSnapshot
                {
                    HasComposer = true,
                    Draft = string.Empty,
                    Conversation = new[] { "質問の文章", "回答の途中" },
                    Limit = Limit,
                    LimitIsLatest = LimitIsLatest,
                };

            public SendResult Send(string message, IReadOnlyList<string> marks)
            {
                Attempts++;
                Assert.Equal("続き", message);
                Assert.Equal(new[] { "質問の文章", "回答の途中" }, marks);
                if (Result == SendStatus.Sent)
                {
                    SentAt.Add(Now);
                    AfterSend?.Invoke();
                }

                return new SendResult(Result);
            }
        }
    }
}
