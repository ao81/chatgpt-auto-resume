const { app, BrowserWindow } = require('electron');
const http = require('http');

// テストからHTTPで画面を操作し、送信された文章を読み取る。
const port = Number(process.env.FAKE_CHATGPT_PORT);

app.whenReady().then(() => {
  const window = new BrowserWindow({
    width: 1000,
    height: 700,
    title: 'ChatGPT',
    webPreferences: { nodeIntegration: true, contextIsolation: false, backgroundThrottling: false },
  });
  const loaded = window.loadFile('index.html');

  http.createServer(async (request, response) => {
    const url = new URL(request.url, 'http://localhost');
    try {
      await loaded;
      if (url.pathname === '/minimize') window.minimize();
      else if (url.pathname !== '/state') {
        const call = `fake[${JSON.stringify(url.pathname.slice(1))}](${JSON.stringify(url.searchParams.get('text'))})`;
        await window.webContents.executeJavaScript(call);
      }
      const state = await window.webContents.executeJavaScript('fake.state()');
      response.end(JSON.stringify(state));
    } catch (error) {
      response.statusCode = 500;
      response.end(String(error));
    }
  }).listen(port, '127.0.0.1');
});

app.on('window-all-closed', () => app.quit());
