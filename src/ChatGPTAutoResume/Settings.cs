using System;
using System.Collections.Generic;
using System.IO;

namespace ChatGPTAutoResume
{
    /// <summary>送る文章と、使用者が登録した入力欄の案内文。%LOCALAPPDATA%\ChatGPTAutoResume に保存する。</summary>
    internal sealed class Settings
    {
        public const string DefaultMessage =
            "使用量の上限で中断しました。直前の回答が途切れていれば、途切れた箇所から続きを書いてください。" +
            "回答が始まっていなければ、直前の質問に答えてください。" +
            "すでに最後まで書き終えていれば「完了済み」とだけ答えてください。";

        private readonly string _folder;
        private readonly HashSet<string> _placeholders;

        public Settings(string? folder = null)
        {
            _folder = folder
                ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ChatGPTAutoResume");
            Message = Load("message.txt", DefaultMessage);
            _placeholders = new HashSet<string>(
                Load("placeholders.txt", string.Empty).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));
        }

        public string Message { get; set; }

        public bool IsPlaceholder(string text)
        {
            lock (_placeholders)
            {
                return _placeholders.Contains(text);
            }
        }

        public void AddPlaceholder(string text)
        {
            lock (_placeholders)
            {
                _placeholders.Add(text);
            }
        }

        public void Save()
        {
            Directory.CreateDirectory(_folder);
            File.WriteAllText(Path.Combine(_folder, "message.txt"), Message);
            lock (_placeholders)
            {
                File.WriteAllLines(Path.Combine(_folder, "placeholders.txt"), _placeholders);
            }
        }

        private string Load(string name, string fallback)
        {
            try
            {
                var text = File.ReadAllText(Path.Combine(_folder, name)).Trim();
                return text.Length == 0 ? fallback : text;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return fallback;
            }
        }
    }
}
