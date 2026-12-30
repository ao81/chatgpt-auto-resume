using System;
using System.Globalization;
using Xunit;

namespace ChatGPTAutoResume.Tests
{
    public class LimitTextTests
    {
        private static readonly DateTime Now = new DateTime(2026, 12, 31, 20, 0, 0);

        [Theory]
        [InlineData("You've hit your usage limit. Upgrade your plan or add credits to continue, or try again at 20 Aug 2026, 16:29.", "2026-08-20 16:29")]
        [InlineData("You've hit your usage limit. Upgrade to Plus to continue using Codex, or try again at Dec 7th, 2026 10:03 AM.", "2026-12-07 10:03")]
        [InlineData("You've hit your usage limit. Try again at 11:03 PM.", "2026-12-31 23:03")]
        [InlineData("You've hit your usage limit. Try again at 12:15 AM.", "2027-01-01 00:15")]
        [InlineData("You've hit your usage limit. Try again at 1:03 PM.", "2026-12-31 13:03")]
        [InlineData("You’ve hit your limit. Try again at 9 PM.", "2026-12-31 21:00")]
        [InlineData("You've hit your limit. Try again tomorrow at 9:05 a.m.", "2027-01-01 09:05")]
        [InlineData("You've reached your 5-hour work usage limit. Resets at 21:41", "2026-12-31 21:41")]
        [InlineData("You've reached your usage limit, or try again after Jan 2, 00:08.", "2027-01-02 00:08")]
        [InlineData("You've hit your limit. Try again in 3 hours 20 minutes.", "2026-12-31 23:20")]
        [InlineData("You've hit your limit. Try again in 45 minutes", "2026-12-31 20:45")]
        [InlineData("5時間の使用量の上限に達しました。午後9:10以降にもう一度お試しください。", "2026-12-31 21:10")]
        [InlineData("使用量の上限に達しました。1月2日 午前4:10 にリセットされます。", "2027-01-02 04:10")]
        [InlineData("制限に達しました。2時間15分後に再試行してください。", "2026-12-31 22:15")]
        [InlineData("上限に達しました。23時5分にリセットされます。", "2026-12-31 23:05")]
        [InlineData("上限に達しました。2027年1月3日 0:30 以降に使えます。", "2027-01-03 00:30")]
        [InlineData("利用上限に達したため、23:52まで利用できません", "2026-12-31 23:52")]
        [InlineData("利用上限に達したため、0:52まで利用できません", "2027-01-01 00:52")]
        [InlineData("利用上限に達したため、1月3日 5:52まで利用できません", "2027-01-03 05:52")]
        [InlineData("使用制限に達しました。午後9:10 以降にもう一度お試しください。", "2026-12-31 21:10")]
        [InlineData("今週の利用上限に達しました。次回リセットは1月3日です。", "2027-01-04 00:00")]
        public void 回復時刻を読み取る(string text, string expected)
        {
            Assert.True(LimitText.IsLimit(text));
            Assert.Equal(DateTime.Parse(expected, CultureInfo.InvariantCulture), LimitText.ParseReset(text, Now));
        }

        [Theory]
        [InlineData("You've hit your limit. Please try again later.")]
        [InlineData("You're out of Codex and Work usage")]
        [InlineData("5時間の上限に達しました。")]
        [InlineData("ChatGPT の利用上限に達しました")]
        [InlineData("使用量を使い切りました。")]
        [InlineData("利用上限に達したため、現在は利用できません")]
        public void 時刻のない上限は時刻なしとして扱う(string text)
        {
            Assert.True(LimitText.IsLimit(text));
            Assert.Null(LimitText.ParseReset(text, Now));
        }

        [Theory]
        [InlineData("コンデンサの容量には上限があります。")]
        [InlineData("The limit of f(x) as x approaches 0 is 1.")]
        [InlineData("When you have reached your credit limit, the card is declined at 9:00 PM.")]
        [InlineData("上限に達した場合の処理を書きます。")]
        [InlineData("利用上限に達したため、9:00に処理を止めました。")]
        [InlineData("バッファの上限に達したため、データを書き込みできません。")]
        [InlineData("「使用制限に達しました」と表示されたら、9:00まで待ちます。")]
        public void 普通の文章は上限とみなさない(string text) => Assert.False(LimitText.IsLimit(text));

        [Theory]
        [InlineData("上限に達しました。25:10 に回復します。")]
        [InlineData("上限に達しました。2月30日 4:10 に回復します。")]
        public void 存在しない日時は読み取らない(string text) => Assert.Null(LimitText.ParseReset(text, Now));

        [Theory]
        [InlineData(@"C:\Program Files\WindowsApps\OpenAI.Codex_1.2.3.0_x64__2p2nqsd0c76g0\app\Renamed.exe", true)]
        [InlineData(@"D:\Apps\ChatGPT.exe", true)]
        [InlineData(@"D:\Apps\ChatGPTAutoResume.exe", false)]
        [InlineData("", false)]
        public void ChatGPTのプログラムを見分ける(string path, bool expected) => Assert.Equal(expected, ChatWindow.IsChatGpt(path));
    }
}
