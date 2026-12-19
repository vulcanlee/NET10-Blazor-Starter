// HTTP＋IP 的發佈版啟動測試（0.10.78 起）：一般模式與關閉 JIT（模擬 Edge 的「增強您在網路上的安全性」）都必須能開登入頁。
// Edge 的增強安全性預設套用在不常去的網站，第一次開系統的電腦最常遇到；它關掉 JIT 後 WASM 改用直譯器，
// .NET 11 預設的 WASM 例外處理（exnref）直譯器不支援，所以前端建置改用 JavaScript 例外處理（MyProject.Web.Client.csproj）。
// PLAYWRIGHT_CORE_DIR 指向 repo 外的 playwright-core；E2E_BASE_URL 必須是 HTTP 的非 loopback IP 網址（非安全內容，跟現場一樣）；
// 瀏覽器預設本機 64 位元 Edge（E2E_CHROME 可改）。⚠️ 只有 Edge 內建 WASM 直譯器：Chrome 在 --jitless 下沒有 WebAssembly（0.10.78 實測），
// 關閉 JIT 的模式一定失敗、也不是 Chrome 使用者會遇到的情境，所以不要改用 Chrome 跑。啟動方式見 scripts/e2e/README.md。
import assert from 'node:assert/strict';
import { isIP } from 'node:net';
import { join } from 'node:path';
import { pathToFileURL } from 'node:url';

const url = new URL(process.env.E2E_BASE_URL ?? '');
assert.equal(url.protocol, 'http:', '請用 HTTP 驗證非安全內容的啟動路徑。');
assert.ok(isIP(url.hostname), '請用 IP 網址驗證。');
const { chromium } = await import(pathToFileURL(join(process.env.PLAYWRIGHT_CORE_DIR, 'index.mjs')).href);

for (const jitless of [false, true]) {
  const browser = await chromium.launch({
    executablePath: process.env.E2E_CHROME ?? 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',
    headless: true,
    args: jitless ? ['--js-flags=--jitless --wasm-jitless'] : [],
  });
  try {
    const page = await browser.newPage({ baseURL: url.href, serviceWorkers: 'block' });
    const errors = [];
    page.on('pageerror', error => errors.push(error.message));
    await page.goto('/Auths/Login');
    assert.equal(await page.evaluate(() => window.isSecureContext), false, '請使用非 loopback 的 IP。');
    await page.locator('#account, .app-loading-jitless:visible').first().waitFor({ timeout: 60000 });
    assert.equal(await page.locator('#account').isVisible(), true, errors.join('\n') || await page.locator('#app').innerText());
    assert.equal(await page.locator('.app-loading-jitless').isVisible(), false);

    // 呼叫不存在的 .NET 方法，讓正式執行環境真的拋出並捕捉 managed 例外，不能只驗證靜態畫面。
    const message = await page.evaluate(async () => {
      try {
        await DotNet.invokeMethodAsync('MyProject.Web.Client', 'JitlessRegressionMissingMethod');
        return '';
      } catch (error) {
        return error.message;
      }
    });
    assert.match(message, /JitlessRegressionMissingMethod/);
    assert.doesNotMatch(message, /unreachable|RuntimeError|exnref/i);
    await page.reload();
    await page.locator('#account').waitFor({ timeout: 60000 });
    assert.deepEqual(errors, []);
    console.log(JSON.stringify({ jitless, loginPage: true, managedException: true, reload: true }));
  } finally {
    await browser.close();
  }
}
