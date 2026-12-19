// 啟動 Blazor WebAssembly（0.10.36 起改成手動啟動；index.html 的 blazor.webassembly 腳本設 autostart="false"）。
// 目的：啟動失敗（程式檔下載失敗、完整性驗證不符、瀏覽器不支援…）時接得到，交給 client-error-reporter.js 記成 boot 錯誤。
// ⚠️ .NET 11 的下載失敗多半不會讓 Blazor.start() 失敗，而是變成未處理的 Promise 拒絕；client-error-reporter.js 在
// 這裡通知「已啟動」之前收到的錯誤一律記成 boot，所以兩種情況都接得到。
// 這時還沒有登入，錯誤先存在瀏覽器，等下一次成功啟動並登入後才送到伺服器（同一個瀏覽器）。
// ⚠️ 不能改成行內腳本：CSP 只允許 import map 這一段行內腳本。
(function () {
    'use strict';

    function reportBoot(message, stack) {
        console.error('Blazor WebAssembly failed to start.', message);
        if (window.appClientErrors) {
            window.appClientErrors.report('boot', message, stack || '', 'app-start.js');
        }
    }

    // .NET 11 預設的執行環境依賴 WASM 例外處理（exnref），瀏覽器關掉 JIT、改用 WASM 直譯器時（例如 Edge 的「增強您在網路上的安全性」）會啟動失敗。
    // 0.10.78 起建置改用 JavaScript 例外處理（csproj 的 WasmEnableExceptionHandling）；仍保留監聽，供舊版執行環境或不支援的瀏覽器
    // 把載入卡片立刻換成說明怎麼處理的那一句（app.css 的 .app-boot-jitless）。
    // 這個錯誤是未處理的 Promise 拒絕，不會進下面的 catch，所以另外監聽；錯誤照樣由 client-error-reporter.js 記成 boot。
    // 啟動成功後卡片已被取代，加上 class 也看不到，所以不必限定在啟動前。
    const jitlessPattern = /doesn't support WASM exception handling|exnref/i;

    function showJitlessHint(message) {
        if (jitlessPattern.test(message || '')) {
            document.documentElement.classList.add('app-boot-jitless');
        }
    }

    window.addEventListener('error', function (event) {
        showJitlessHint((event.error && event.error.message) || event.message);
    });
    window.addEventListener('unhandledrejection', function (event) {
        const reason = event.reason;
        showJitlessHint((reason && reason.message) || String(reason));
    });

    if (!window.Blazor || typeof window.Blazor.start !== 'function') {
        reportBoot('The Blazor WebAssembly script did not load.', '');
        return;
    }

    window.Blazor.start().then(function () {
        if (window.appClientErrors) {
            window.appClientErrors.started();
        }
    }).catch(function (error) {
        const message = (error && error.message) || String(error);
        showJitlessHint(message);
        reportBoot(message, error && error.stack);
    });
})();
