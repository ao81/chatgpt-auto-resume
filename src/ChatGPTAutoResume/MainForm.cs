using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace ChatGPTAutoResume
{
    internal sealed class MainForm : Form
    {
        /// <summary>「1」にすると待ち時間を短くする環境変数。通しテストだけで使う。</summary>
        internal const string ShortWaitVariable = "CHATGPT_AUTO_RESUME_SHORT_WAIT";

        /// <summary>待ち時間を短くしたときに、回復時刻から余分に待つ時間。</summary>
        internal static readonly TimeSpan ShortMargin = TimeSpan.FromSeconds(2);

        private static readonly bool ShortWait = Environment.GetEnvironmentVariable(ShortWaitVariable) == "1";
        private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(ShortWait ? 1 : 10);

        private readonly Settings _settings;
        private readonly TextBox _message = new TextBox { Name = "MessageBox", Multiline = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill };
        private readonly CheckBox _useTime = new CheckBox { Name = "UseTimeCheck", Text = "再開する時刻を自分で指定する", AutoSize = true };
        private readonly DateTimePicker _time = new DateTimePicker { Name = "TimePicker", Format = DateTimePickerFormat.Custom, CustomFormat = "HH:mm", ShowUpDown = true, Width = 80, Enabled = false };
        private readonly Button _check = new Button { Name = "CheckButton", Text = "画面を確認", AutoSize = true, Padding = new Padding(8, 2, 8, 2) };
        private readonly Button _start = new Button { Name = "StartButton", Text = "開始", AutoSize = true, Padding = new Padding(16, 2, 16, 2) };
        private readonly Button _stop = new Button { Name = "StopButton", Text = "停止", AutoSize = true, Padding = new Padding(16, 2, 16, 2), Enabled = false };
        private readonly TextBox _log = new TextBox { Name = "LogBox", Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, BackColor = SystemColors.Window };

        private ManualResetEvent? _stopSignal;

        public MainForm(Settings settings)
        {
            _settings = settings;
            Text = "ChatGPT Auto Resume";
            Font = new Font("Yu Gothic UI", 9F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(560, 420);
            MinimumSize = new Size(480, 360);
            StartPosition = FormStartPosition.CenterScreen;

            _message.Text = settings.Message;
            _time.Value = DateTime.Now.AddHours(1);

            var timeRow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = Padding.Empty };
            timeRow.Controls.AddRange(new Control[] { _useTime, _time });
            var buttonRow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = Padding.Empty };
            buttonRow.Controls.AddRange(new Control[] { _check, _start, _stop });

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(10), ColumnCount = 1, RowCount = 6 };
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 30));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 70));
            layout.Controls.Add(new Label { Text = "回復後に送る文章", AutoSize = true });
            layout.Controls.Add(_message);
            layout.Controls.Add(timeRow);
            layout.Controls.Add(buttonRow);
            layout.Controls.Add(new Label { Text = "記録", AutoSize = true });
            layout.Controls.Add(_log);
            Controls.Add(layout);
            ActiveControl = _check; // 起動直後のキー入力で、送る文章を上書きしないため

            _useTime.CheckedChanged += (_, _) => _time.Enabled = _useTime.Checked;
            _check.Click += (_, _) => RunWorker(app => CheckScreen(app));
            _start.Click += (_, _) => Start();
            _stop.Click += (_, _) => _stopSignal?.Set();
            FormClosing += (_, _) => _stopSignal?.Set();
        }

        private void Start()
        {
            var message = _message.Text.Trim();
            if (message.Length == 0)
            {
                MessageBox.Show(this, "送る文章を入力してください。", Text);
                return;
            }

            _settings.Message = message;
            SaveSettings();

            DateTime? at = null;
            if (_useTime.Checked)
            {
                at = DateTime.Today.Add(new TimeSpan(_time.Value.Hour, _time.Value.Minute, 0));
                if (at <= DateTime.Now)
                {
                    at = at.Value.AddDays(1);
                }
            }

            RunWorker(app => Monitor(app, message, at));
        }

        /// <summary>画面の読み取りと送信は、画面を止めないよう専用のSTAスレッドで行う。</summary>
        private void RunWorker(Action<ChatWindow> action)
        {
            _stopSignal = new ManualResetEvent(false);
            SetRunning(true);
            var worker = new Thread(() =>
            {
                try
                {
                    action(new ChatWindow(_settings.IsPlaceholder));
                }
                catch (Exception e)
                {
                    Log("エラーのため停止しました: " + e.Message);
                }

                Post(() => SetRunning(false));
            });
            worker.SetApartmentState(ApartmentState.STA);
            worker.IsBackground = true;
            worker.Start();
        }

        private void Monitor(ChatWindow app, string message, DateTime? at)
        {
            var stop = _stopSignal!;
            var monitor = new ResumeMonitor(app, message, Log, ShortWait ? ShortMargin : null);
            CheckScreen(app);
            if (stop.WaitOne(0) || (at != null && !monitor.Schedule(at.Value)))
            {
                return;
            }

            // 監視中は自動スリープと画面消灯を止める。
            NativeMethods.SetThreadExecutionState(
                NativeMethods.EsContinuous | NativeMethods.EsSystemRequired | NativeMethods.EsDisplayRequired);
            try
            {
                do
                {
                    monitor.Tick(DateTime.Now);
                }
                while (!monitor.Finished && !stop.WaitOne(PollInterval));
            }
            finally
            {
                NativeMethods.SetThreadExecutionState(NativeMethods.EsContinuous);
            }

            Log("停止しました。");
        }

        /// <summary>ChatGPTの画面を認識できるかを調べる。何も送らない。</summary>
        private void CheckScreen(ChatWindow app)
        {
            ChatSnapshot? snapshot = null;
            for (var i = 0; i < 5 && !(snapshot is { HasComposer: true } && snapshot.Conversation.Count > 0); i++)
            {
                // 1回目の読み取りをきっかけに、ChatGPT側が画面の情報を公開し始めることがある。
                snapshot = app.Read();
                if (snapshot == null || _stopSignal!.WaitOne(1000))
                {
                    break;
                }
            }

            if (snapshot == null)
            {
                Log("確認: ChatGPTのウィンドウが見つからないか、最小化されています。");
                return;
            }

            Log($"確認: 入力欄 {(snapshot.HasComposer ? "○" : "×")} / 会話の文章 {snapshot.Conversation.Count}個 / 上限の表示 {snapshot.Limit ?? "なし"}");
            if (snapshot.HasComposer && snapshot.Draft == null)
            {
                Log("確認: 入力欄の内容を読み取れないため、このままでは送信できません。");
            }
            else if (!string.IsNullOrEmpty(snapshot.Draft))
            {
                AskPlaceholder(snapshot.Draft!);
            }
        }

        private void AskPlaceholder(string draft)
        {
            Invoke(new Action(() =>
            {
                var answer = MessageBox.Show(
                    this,
                    $"入力欄から次の文章を読み取りました。\n\n「{ChatSnapshot.Shorten(draft)}」\n\nこれは、何も入力していないときに表示される案内文ですか？\n自分で書いた文章なら「いいえ」を選んでください。",
                    Text,
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question,
                    MessageBoxDefaultButton.Button2);
                if (answer == DialogResult.Yes)
                {
                    _settings.AddPlaceholder(draft);
                    SaveSettings();
                    Log("確認: 案内文として登録しました。");
                }
                else
                {
                    Log("確認: 入力欄に文章がある間は送信しません。");
                }
            }));
        }

        private void SaveSettings()
        {
            try
            {
                _settings.Save();
            }
            catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException)
            {
                Log("設定を保存できませんでした: " + e.Message);
            }
        }

        private void SetRunning(bool running)
        {
            _check.Enabled = _start.Enabled = _message.Enabled = _useTime.Enabled = !running;
            _time.Enabled = !running && _useTime.Checked;
            _stop.Enabled = running;
        }

        private void Log(string text) =>
            Post(() => _log.AppendText($"[{DateTime.Now:HH:mm:ss}] {text}{Environment.NewLine}"));

        private void Post(Action action)
        {
            try
            {
                BeginInvoke(action);
            }
            catch (InvalidOperationException)
            {
                // ウィンドウを閉じた後の通知は捨てる。
            }
        }
    }
}
