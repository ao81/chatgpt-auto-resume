using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;
using Xunit;
using Xunit.Abstractions;

namespace ChatGPTAutoResume.Tests
{
    /// <summary>Windows上で模擬アプリを実際に読み取り、キー入力で送信する。</summary>
    [Trait("Category", "E2E")]
    public sealed class EndToEndTests
    {
        /// <summary>日本語表示の実物で、見出しの下に出る文章。</summary>
        private const string LimitDetail =
            "アップグレードやクレジットの追加で、今すぐ利用枠を増やせます。または、新しい即時チャットを始めて、使用量がリセットされるまでご利用ください。";

        private readonly ITestOutputHelper _output;

        public EndToEndTests(ITestOutputHelper output) => _output = output;

        [E2EFact]
        public void 上限の表示と会話を読み取る() => Run((fake, window) =>
        {
            fake.Do("limit", "You've hit your usage limit. |Upgrade your plan| or try again at 9:30 PM.");
            var snapshot = Read(window);

            Assert.Equal(string.Empty, snapshot.Draft);
            Assert.Contains("9:30 PM", snapshot.Limit);
            Assert.True(snapshot.LimitIsLatest);
            Assert.Equal("トランジスタの説明の途中で", snapshot.Conversation.Last());
            Assert.Equal(41, snapshot.Conversation.Count);
        });

        [E2EFact]
        public void 日本語の上限の表示を読み取る() => Run((fake, window) =>
        {
            fake.Do("limit", "利用上限に達したため、5:52まで利用できません\n" + LimitDetail);
            var snapshot = Read(window);

            Assert.Equal("利用上限に達したため、5:52まで利用できません", snapshot.Limit);
            Assert.Equal(string.Empty, snapshot.Draft);
        });

        [E2EFact]
        public void 時刻のない上限の表示を読み取る() => Run((fake, window) =>
        {
            fake.Do("limit", "You've hit your limit. Please try again later.");
            var snapshot = Read(window);

            Assert.Equal("You've hit your limit. Please try again later.", snapshot.Limit);
            Assert.True(snapshot.LimitIsLatest);
        });

        [E2EFact]
        public void 続きの依頼を送りクリップボードを戻す() => Run((fake, window) =>
        {
            Clipboard.SetText("元の内容");
            var marks = Read(window).Marks;

            Assert.Equal(SendStatus.Sent, Send(window, marks));
            Assert.Equal(new[] { Settings.DefaultMessage }, fake.Sent);
            Assert.Equal(string.Empty, fake.Draft);
            Assert.Equal("元の内容", Clipboard.GetText());
        });

        [E2EFact]
        public void 最小化していても元に戻して送る() => Run((fake, window) =>
        {
            var marks = Read(window).Marks;
            fake.Do("minimize");
            Thread.Sleep(1000);
            Assert.Null(window.Read());

            Assert.Equal(SendStatus.Sent, Send(window, marks));
            Assert.Equal(new[] { Settings.DefaultMessage }, fake.Sent);
        });

        [E2EFact]
        public void 上までスクロールしていても送る() => Run((fake, window) =>
        {
            var marks = Read(window).Marks;
            fake.Do("scrollTop");

            Assert.Equal(SendStatus.Sent, Send(window, marks));
            Assert.Single(fake.Sent);
        });

        [E2EFact]
        public void 別のチャットには送らず元のチャットに戻ると送る() => Run((fake, window) =>
        {
            var marks = Read(window).Marks;
            fake.Do("chat", "旅行");
            Assert.Equal(SendStatus.NotReady, Send(window, marks));
            Assert.Empty(fake.Sent);

            fake.Do("chat", "トランジスタ");
            Assert.Equal(SendStatus.Sent, Send(window, marks));
            Assert.Single(fake.Sent);
        });

        [E2EFact]
        public void 共通の表示が多い短いチャットでも取り違えない() => Run((fake, window) =>
        {
            fake.Do("shortChat", "設計の検討結果をまとめてください。");
            var marks = Read(window).Marks;
            fake.Do("shortChat", "旅行の計画を立ててください。");
            Assert.Equal(SendStatus.NotReady, Send(window, marks));
            Assert.Empty(fake.Sent);

            fake.Do("shortChat", "設計の検討結果をまとめてください。");
            Assert.Equal(SendStatus.Sent, Send(window, marks));
            Assert.Single(fake.Sent);
        });

        [E2EFact]
        public void 下書きがあれば送らず下書きを残す() => Run((fake, window) =>
        {
            var marks = Read(window).Marks;
            fake.Do("draft", "書きかけの質問");

            Assert.Equal(SendStatus.NotReady, Send(window, marks));
            Assert.Empty(fake.Sent);
            Assert.Equal("書きかけの質問", fake.Draft);
        });

        [E2EFact]
        public void 会話が進んでいれば送らない() => Run((fake, window) =>
        {
            var marks = Read(window).Marks;
            foreach (var text in new[] { "自分で続きを頼みました", "回答の続きです", "回答の最後です" })
            {
                fake.Do("message", text);
            }

            Assert.Equal(SendStatus.AlreadyResumed, Send(window, marks));
            Assert.Empty(fake.Sent);
        });

        [E2EFact]
        public void 未知の案内文は登録するまで下書きとして扱う()
        {
            var registered = new HashSet<string>();
            Run(
                (fake, window) =>
                {
                    fake.Do("placeholder", "未知の案内文です");
                    var snapshot = Read(window);
                    _output.WriteLine($"案内文の読み取り結果: [{snapshot.Draft}]");
                    if (snapshot.Draft != string.Empty)
                    {
                        Assert.Equal(SendStatus.NotReady, Send(window, snapshot.Marks));
                        Assert.Empty(fake.Sent);
                        registered.Add(snapshot.Draft!);
                    }

                    Assert.Equal(SendStatus.Sent, Send(window, snapshot.Marks));
                    Assert.Single(fake.Sent);
                },
                registered.Contains);
        }

        [E2EFact]
        public void 配布するアプリが上限の検出から送信まで行う() => Run((fake, _) =>
        {
            var start = new ProcessStartInfo(typeof(ResumeMonitor).Assembly.Location) { UseShellExecute = false };
            start.EnvironmentVariables[MainForm.ShortWaitVariable] = "1";
            using var app = Process.Start(start)!;
            try
            {
                app.WaitForInputIdle();
                AutomationElement? form = null;
                Assert.True(WaitUntil(() => (form = FindWindow(app.Id)) != null, 30));

                Find(form!, "StartButton").Invoke();
                Assert.True(WaitUntil(() => Log(form!).Contains("監視中です"), 60), Log(form!));

                // 表示は分単位なので、検出にかかる時間を見込み、15秒以上先で最も近い「0秒」を回復時刻にする。
                var reset = DateTime.Now.AddSeconds(75);
                reset = reset.AddTicks(-(reset.Ticks % TimeSpan.TicksPerMinute));
                fake.Do("limit", $"利用上限に達したため、{reset:H:mm}まで利用できません\n{LimitDetail}");
                Assert.True(WaitUntil(() => Log(form!).Contains("上限を検出しました"), 60), Log(form!));
                Assert.Empty(fake.Sent);

                Assert.True(WaitUntil(() => Log(form!).Contains("続きの依頼を送りました"), 150), Log(form!));
                Assert.True(DateTime.Now >= reset + MainForm.ShortMargin);

                // 上限の表示が残っていても、もう一度送らない。
                Thread.Sleep(5000);
                Assert.Equal(new[] { Settings.DefaultMessage }, fake.Sent);

                Find(form!, "StopButton").Invoke();
                Assert.True(WaitUntil(() => Log(form!).TrimEnd().EndsWith("停止しました。"), 60), Log(form!));
                _output.WriteLine(Log(form!));
            }
            finally
            {
                if (!app.CloseMainWindow() || !app.WaitForExit(10000))
                {
                    app.Kill();
                }
            }
        });

        private static ChatSnapshot Read(ChatWindow window)
        {
            ChatSnapshot? snapshot = null;
            Assert.True(WaitUntil(() => (snapshot = window.Read()) is { HasComposer: true, Draft: not null } s && s.Conversation.Count > 0, 30));
            return snapshot!;
        }

        /// <summary>画面の更新と、直前のテストのキー入力から3秒たつのを待って、送信を1回試みる。</summary>
        private SendStatus Send(ChatWindow window, IReadOnlyList<string> marks)
        {
            Thread.Sleep(1000);
            Assert.True(WaitUntil(() => NativeMethods.GetIdleTime() >= TimeSpan.FromSeconds(3.5), 30));
            var result = window.Send(Settings.DefaultMessage, marks);
            _output.WriteLine($"{result.Status}: {result.Detail}");
            return result.Status;
        }

        private static AutomationElement? FindWindow(int processId) =>
            AutomationElement.RootElement.FindFirst(
                TreeScope.Children,
                new PropertyCondition(AutomationElement.ProcessIdProperty, processId));

        private static Control Find(AutomationElement form, string id) =>
            new Control(form.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, id)));

        private static string Log(AutomationElement form) => Find(form, "LogBox").Text;

        private static bool WaitUntil(Func<bool> condition, int seconds)
        {
            for (var watch = Stopwatch.StartNew(); watch.Elapsed.TotalSeconds < seconds; Thread.Sleep(500))
            {
                if (condition())
                {
                    return true;
                }
            }

            return condition();
        }

        /// <summary>クリップボードを使うため、STAスレッドで実行する。</summary>
        private static void Run(Action<FakeChatGpt, ChatWindow> test, Func<string, bool>? isPlaceholder = null)
        {
            Exception? error = null;
            var thread = new Thread(() =>
            {
                try
                {
                    using var fake = new FakeChatGpt();
                    test(fake, new ChatWindow(isPlaceholder ?? (_ => false)));
                }
                catch (Exception e)
                {
                    error = e;
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            if (error != null)
            {
                ExceptionDispatchInfo.Capture(error).Throw();
            }
        }

        private readonly struct Control
        {
            private readonly AutomationElement _element;

            public Control(AutomationElement element) => _element = element;

            public string Text => ((TextPattern)_element.GetCurrentPattern(TextPattern.Pattern)).DocumentRange.GetText(-1);

            public void Invoke() => ((InvokePattern)_element.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
        }
    }
}
