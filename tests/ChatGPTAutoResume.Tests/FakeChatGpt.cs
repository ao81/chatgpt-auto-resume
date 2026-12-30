using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Sockets;
using System.Net;
using System.Threading;
using System.Web.Script.Serialization;

namespace ChatGPTAutoResume.Tests
{
    /// <summary>tests/fake-chatgpt の模擬アプリを起動し、HTTPで操作する。</summary>
    internal sealed class FakeChatGpt : IDisposable
    {
        private readonly HttpClient _http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        private readonly Process _process;

        public FakeChatGpt()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();

            _http.BaseAddress = new Uri($"http://127.0.0.1:{port}/");
            var start = new ProcessStartInfo(E2EFactAttribute.FakeAppPath!) { UseShellExecute = false };
            start.EnvironmentVariables["FAKE_CHATGPT_PORT"] = port.ToString();
            _process = Process.Start(start)!;

            for (var i = 0; ; i++)
            {
                try
                {
                    Do("state");
                    return;
                }
                catch (Exception e) when (i < 60 && e is AggregateException)
                {
                    Thread.Sleep(500);
                }
            }
        }

        public IReadOnlyList<string> Sent => ((System.Collections.ArrayList)Do("state")["sent"]).Cast<string>().ToArray();

        public string Draft => (string)Do("state")["draft"];

        public Dictionary<string, object> Do(string command, string text = "")
        {
            var response = _http.GetAsync($"{command}?text={Uri.EscapeDataString(text)}").Result;
            var body = response.Content.ReadAsStringAsync().Result;
            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException(body);
            }

            return new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(body);
        }

        public void Dispose()
        {
            _process.CloseMainWindow();
            if (!_process.WaitForExit(10000))
            {
                _process.Kill();
                _process.WaitForExit();
            }

            _process.Dispose();
            _http.Dispose();
        }
    }

    /// <summary>模擬アプリの場所が FAKE_CHATGPT_EXE にあるときだけ実行するテスト。</summary>
    internal sealed class E2EFactAttribute : Xunit.FactAttribute
    {
        public E2EFactAttribute()
        {
            if (!File.Exists(FakeAppPath))
            {
                Skip = "環境変数 FAKE_CHATGPT_EXE に模擬アプリの場所を設定してください。";
            }
        }

        public static string? FakeAppPath => Environment.GetEnvironmentVariable("FAKE_CHATGPT_EXE");
    }
}
