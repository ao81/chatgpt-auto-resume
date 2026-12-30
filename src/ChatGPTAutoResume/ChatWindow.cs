using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;

namespace ChatGPTAutoResume
{
    /// <summary>ChatGPTのウィンドウを読み取り、入力欄へ文章を送る。クリップボードを使うため、STAスレッドから呼ぶ。</summary>
    internal sealed class ChatWindow : IChatApp
    {
        private static readonly string[] ProgramNames = { "ChatGPT.exe", "Codex.exe" };

        /// <summary>入力欄が空のときに表示される、既知の案内文。入力済みの文章と同じ形で読み取られる。</summary>
        private static readonly string[] KnownPlaceholders = { "Work モードで作成", "質問してみましょう", "Ask anything" };

        private static readonly TimeSpan RequiredIdle = TimeSpan.FromSeconds(3);

        private readonly Func<string, bool> _isPlaceholder;

        /// <param name="isPlaceholder">使用者が案内文として登録した文章かを返す関数。</param>
        public ChatWindow(Func<string, bool> isPlaceholder) => _isPlaceholder = isPlaceholder;

        public ChatSnapshot? Read()
        {
            var window = FindWindow();
            return window == IntPtr.Zero || NativeMethods.IsIconic(window) ? null : Read(window)?.Snapshot;
        }

        public SendResult Send(string message, IReadOnlyList<string> marks)
        {
            var window = FindWindow();
            if (window == IntPtr.Zero)
            {
                return NotReady("ChatGPTが起動していません。");
            }

            // 送れない状態なら、前面に出す前に戻る。作業中の画面を奪わないため。
            if (!NativeMethods.IsIconic(window))
            {
                var blocked = Check(Read(window), marks);
                if (blocked != null)
                {
                    return blocked.Value;
                }
            }

            if (NativeMethods.GetIdleTime() < RequiredIdle)
            {
                return NotReady("キーボードかマウスを操作中です。手を止めると送ります。");
            }

            if (!Activate(window))
            {
                return NotReady("ChatGPTを前面に出せません。PCがロックされている場合は、解除後に送ります。");
            }

            Screen? screen = null;
            WaitUntil(() => (screen = Read(window)) is { Composer: not null } s && s.Snapshot.Conversation.Count > 0, 10);
            var problem = Check(screen, marks);
            if (problem != null)
            {
                return problem.Value;
            }

            return Paste(window, screen!.Composer!, message);
        }

        private static SendResult NotReady(string detail) => new SendResult(SendStatus.NotReady, detail);

        private static SendResult Failed(string detail) => new SendResult(SendStatus.Failed, detail);

        private static SendResult? Check(Screen? screen, IReadOnlyList<string> marks)
        {
            if (screen?.Composer == null)
            {
                return NotReady("ChatGPTの入力欄が見つかりません。");
            }

            var snapshot = screen.Snapshot;
            if (!ChatSnapshot.IsSameChat(marks, snapshot.Conversation))
            {
                return NotReady("待つ前と別のチャットが開いています。元のチャットを開くと送ります。");
            }

            if (ChatSnapshot.HasProgressed(marks, snapshot.Conversation))
            {
                return new SendResult(SendStatus.AlreadyResumed);
            }

            if (snapshot.Draft == null)
            {
                return NotReady("入力欄の内容を読み取れません。");
            }

            return snapshot.Draft.Length == 0
                ? null
                : NotReady($"入力欄に「{ChatSnapshot.Shorten(snapshot.Draft)}」があります。空にすると送ります。");
        }

        private SendResult Paste(IntPtr window, AutomationElement composer, string message)
        {
            string? backup = null;
            var pasted = false;
            try
            {
                backup = Clipboard.ContainsText() ? Clipboard.GetText() : null;
                composer.SetFocus();
                if (!WaitUntil(() => composer.Current.HasKeyboardFocus, 3) || NativeMethods.GetForegroundWindow() != window)
                {
                    return NotReady("入力欄を選択できません。");
                }

                Clipboard.SetDataObject(message, true, 10, 100);
                pasted = true;
                NativeMethods.PressKeys(NativeMethods.VkControl, NativeMethods.VkV);

                var expected = Compact(message);
                if (!WaitUntil(() => FindComposer(window) is { } c && Compact(ReadDraft(c) ?? string.Empty) == expected, 5))
                {
                    return Failed("文章を貼り付けられたか確認できません。Enterは押していません。入力欄を確認してください。");
                }

                if (NativeMethods.GetForegroundWindow() != window)
                {
                    return Failed("貼り付けた後に別のウィンドウへ切り替わりました。Enterは押していません。");
                }

                NativeMethods.PressKeys(NativeMethods.VkReturn);
                return WaitUntil(() => FindComposer(window) is { } c && ReadDraft(c)?.Length == 0, 10)
                    ? new SendResult(SendStatus.Sent)
                    : Failed("Enterを押しましたが、入力欄に文章が残っています。画面を確認してください。");
            }
            catch (Exception e) when (IsTransient(e))
            {
                return pasted
                    ? Failed("送信中にエラーが起きました。画面を確認してください: " + e.Message)
                    : NotReady("ChatGPTを操作できません: " + e.Message);
            }
            finally
            {
                RestoreClipboard(backup);
            }
        }

        private static void RestoreClipboard(string? text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            try
            {
                Clipboard.SetDataObject(text, true, 10, 100);
            }
            catch (ExternalException)
            {
                // ほかのアプリがクリップボードを使用中。送信の結果には影響しないため続ける。
            }
        }

        private static IntPtr FindWindow()
        {
            var found = IntPtr.Zero;
            NativeMethods.EnumWindows(
                (window, _) =>
                {
                    if (!NativeMethods.IsMainWindow(window) || !IsChatGpt(NativeMethods.GetProgramPath(window)))
                    {
                        return true;
                    }

                    found = window;
                    return false;
                },
                IntPtr.Zero);
            return found;
        }

        /// <summary>実行ファイル名か、Microsoft Store版のパッケージ名で見分ける。</summary>
        internal static bool IsChatGpt(string path) =>
            ProgramNames.Contains(Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)
            || path.IndexOf(@"\WindowsApps\OpenAI.", StringComparison.OrdinalIgnoreCase) >= 0;

        private static bool Activate(IntPtr window)
        {
            if (NativeMethods.IsIconic(window))
            {
                NativeMethods.Restore(window);
            }

            return WaitUntil(
                () =>
                {
                    if (NativeMethods.GetForegroundWindow() == window)
                    {
                        return true;
                    }

                    NativeMethods.BringToFront(window);
                    return false;
                },
                3);
        }

        private Screen? Read(IntPtr window)
        {
            try
            {
                var elements = FindElements(window);
                var composer = PickComposer(elements);
                var snapshot = new ChatSnapshot { HasComposer = composer != null };
                if (composer != null)
                {
                    snapshot.Draft = ReadDraft(composer);
                }

                Fill(snapshot, elements, composer);
                return new Screen(snapshot, composer);
            }
            catch (Exception e) when (IsTransient(e))
            {
                return null; // 読み取り中に画面が変わった。次の周期で読み直す。
            }
        }

        private AutomationElement? FindComposer(IntPtr window)
        {
            try
            {
                return PickComposer(FindElements(window));
            }
            catch (Exception e) when (IsTransient(e))
            {
                return null;
            }
        }

        private static List<AutomationElement> FindElements(IntPtr window)
        {
            var request = new CacheRequest { AutomationElementMode = AutomationElementMode.Full };
            request.Add(AutomationElement.NameProperty);
            request.Add(AutomationElement.AutomationIdProperty);
            request.Add(AutomationElement.ControlTypeProperty);
            request.Add(AutomationElement.BoundingRectangleProperty);
            request.Add(AutomationElement.IsEnabledProperty);
            request.Add(AutomationElement.IsKeyboardFocusableProperty);

            var condition = new OrCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit));
            using (request.Activate())
            {
                return AutomationElement.FromHandle(window)
                    .FindAll(TreeScope.Descendants, condition)
                    .Cast<AutomationElement>()
                    .ToList();
            }
        }

        /// <summary>ChatGPTの入力欄を選ぶ。IDで見つからなければ、最も下にある入力欄とする。</summary>
        private static AutomationElement? PickComposer(IEnumerable<AutomationElement> elements) =>
            elements
                .Where(e => e.Cached.ControlType == ControlType.Edit
                    && e.Cached.IsEnabled
                    && e.Cached.IsKeyboardFocusable
                    && !e.Cached.BoundingRectangle.IsEmpty)
                .OrderByDescending(e => e.Cached.AutomationId == "prompt-textarea")
                .ThenByDescending(e => e.Cached.BoundingRectangle.Bottom)
                .FirstOrDefault();

        private static void Fill(ChatSnapshot snapshot, List<AutomationElement> elements, AutomationElement? composer)
        {
            // 要素は文書の並び順。入力欄より後ろは入力中の文章や注意書きなので、会話に含めない。
            var composerIndex = composer == null ? -1 : elements.IndexOf(composer);
            var texts = elements
                .Select((e, i) => (Element: e, BeforeComposer: i < composerIndex))
                .Where(x => x.Element.Cached.ControlType == ControlType.Text
                    && !string.IsNullOrWhiteSpace(x.Element.Cached.Name)
                    && x.Element.Cached.BoundingRectangle is { IsEmpty: false, Width: > 2, Height: > 2 })
                .Select(x => (Text: x.Element.Cached.Name.Trim(), Bounds: x.Element.Cached.BoundingRectangle, x.BeforeComposer))
                .ToList();

            var limit = texts.FindLastIndex(t => LimitText.IsLimit(t.Text));
            var limitEnd = limit;
            if (limit >= 0)
            {
                // 文の途中にリンクがあると部品が分かれるため、時刻が見つかるまで近くの部品をつなげる。
                var text = new StringBuilder(texts[limit].Text);
                var top = texts[limit].Bounds.Top - 8;
                var bottom = texts[limit].Bounds.Bottom + 80;
                for (var i = limit + 1; i <= limit + 6 && i < texts.Count; i++)
                {
                    if (texts[i].Bounds.Top < top
                        || texts[i].Bounds.Top > bottom
                        || LimitText.ParseReset(text.ToString(), DateTime.Now) != null)
                    {
                        break;
                    }

                    text.Append(' ').Append(texts[i].Text);
                    limitEnd = i;
                }

                if (LimitText.ParseReset(text.ToString(), DateTime.Now) == null)
                {
                    limitEnd = limit;
                    text.Clear().Append(texts[limit].Text);
                }

                snapshot.Limit = text.ToString();
            }

            if (composer == null)
            {
                return;
            }

            var column = composer.Cached.BoundingRectangle;
            var conversation = new List<string>();
            var after = 0;
            for (var i = 0; i < texts.Count; i++)
            {
                var (text, bounds, beforeComposer) = texts[i];
                var inColumn = bounds.Right > column.Left && bounds.Left < column.Right;
                if (!beforeComposer || !inColumn || text.Length < 4 || LimitText.IsLimit(text) || (i >= limit && i <= limitEnd))
                {
                    continue;
                }

                conversation.Add(text);
                after += i > limitEnd ? 1 : 0;
            }

            snapshot.Conversation = conversation;
            snapshot.LimitIsLatest = limit >= 0 && after <= 2;
        }

        private string? ReadDraft(AutomationElement composer)
        {
            try
            {
                string text;
                if (composer.TryGetCurrentPattern(ValuePattern.Pattern, out var value))
                {
                    text = ((ValuePattern)value).Current.Value;
                }
                else if (composer.TryGetCurrentPattern(TextPattern.Pattern, out var range))
                {
                    text = ((TextPattern)range).DocumentRange.GetText(-1);
                }
                else
                {
                    return null;
                }

                text = text.Replace("\uFFFC", string.Empty).Replace("\u200B", string.Empty).Replace("\uFEFF", string.Empty).Trim();
                return KnownPlaceholders.Contains(text) || _isPlaceholder(text) || text == composer.Current.Name
                    ? string.Empty
                    : text;
            }
            catch (Exception e) when (IsTransient(e))
            {
                return null;
            }
        }

        private static string Compact(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

        private static bool IsTransient(Exception e) =>
            e is ElementNotAvailableException or ElementNotEnabledException or ExternalException or InvalidOperationException or TimeoutException;

        private static bool WaitUntil(Func<bool> condition, int seconds)
        {
            var watch = Stopwatch.StartNew();
            while (true)
            {
                if (condition())
                {
                    return true;
                }

                if (watch.Elapsed.TotalSeconds >= seconds)
                {
                    return false;
                }

                Thread.Sleep(200);
            }
        }

        private sealed class Screen
        {
            public Screen(ChatSnapshot snapshot, AutomationElement? composer)
            {
                Snapshot = snapshot;
                Composer = composer;
            }

            public ChatSnapshot Snapshot { get; }

            public AutomationElement? Composer { get; }
        }
    }
}
