using System;
using System.Threading;
using System.Windows.Forms;

namespace ChatGPTAutoResume
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            using var mutex = new Mutex(true, "ChatGPTAutoResume", out var first);
            if (!first)
            {
                MessageBox.Show("ChatGPT Auto Resume はすでに起動しています。", "ChatGPT Auto Resume");
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm(new Settings()));
        }
    }
}
