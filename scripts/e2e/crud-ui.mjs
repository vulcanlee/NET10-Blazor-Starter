// 資料維護頁（分類、團隊、CRUD 產生器產生的頁面）的共用操作（0.10.2 起，WASM 遷移 M3）。
// 選擇器依共用元件的標記：ToolbarIconButton（.toolbar-icon-button）、CrudActionButton（.crud-action-button）、
// 表單對話窗（.form-modal）、確認窗（AntDesign confirm：.ant-modal-confirm）、右下角通知（ERROR_NOTICE／NOTICE，0.10.62 起成功與提醒是自製提示卡 .app-toast）。

/** 打開清單頁，等表格出現（有資料列或空白提示）。 */
export async function openList(page, route) {
  await page.goto(route);
  await page.waitForSelector('.ant-table-wrapper', { timeout: 60000 });
  await page.waitForSelector('.ant-table-row, .ant-empty', { timeout: 30000 });
  await page.waitForTimeout(500);
}

/**
 * 按工具列按鈕（依標籤文字完全相符）。0.10.16 起：以前用「含有」比對，「搜尋」會先比到排在前面的「清空搜尋」
 * （有輸入搜尋字時才出現），變成按了清空——全面實機探索時發現。標籤完全相符的找不到才退回「含有」。
 */
export async function clickToolbar(page, title) {
  const escaped = title.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
  const exact = page.locator('button.toolbar-icon-button', { has: page.locator('.toolbar-icon-button-label', { hasText: new RegExp(`^${escaped}$`) }) });
  if (await exact.count()) {
    await exact.first().click();
    return;
  }

  await page.locator('button.toolbar-icon-button', { hasText: title }).first().click();
}

/**
 * 某一列的操作按鈕（修改、刪除、還原、永久刪除、異動歷程）。0.10.75 起列上沒有的（例如使用者管理的解鎖、強制登出、
 * 重設兩步驟驗證、刪除）收在「更多」選單（RowMoreActions）：先按列上的「更多」，再按選單裡的那一項。
 */
export async function clickRowAction(page, rowText, title) {
  const row = page.locator('.ant-table-row', { hasText: rowText }).first();
  const direct = row.locator('button.crud-action-button:not(.row-more-trigger)', { hasText: title }).first();
  const more = row.locator('button.row-more-trigger');
  // 等列上的按鈕畫出來：按鈕本身或「更多」先出現哪個就用哪個（不能立刻判斷，列可能還沒畫完）。
  await direct.or(more).first().waitFor({ timeout: 30000 });
  if (await direct.count()) {
    await direct.click();
    return;
  }

  await more.click();
  await page.locator('.row-more-menu:visible .row-more-item', { hasText: title }).first().click();
}

/**
 * 不可復原的動作要打字才能按「確定」（0.10.67 起，TypedConfirmField）：確認窗裡有 .typed-confirm-input 時，
 * 填入它的 data-required（永久刪除是那一筆的名稱，清空與清理是「確認」）。沒有就不做事。
 */
export async function fillTypedConfirm(dialog) {
  const input = dialog.locator('.typed-confirm-input');
  if (await input.count()) {
    await input.fill(await input.getAttribute('data-required'));
  }
}

/** 確認窗按下指定的按鈕（例如「儲存」「刪除」「還原」）；等它出現。 */
export async function confirm(page, okText) {
  const dialog = page.locator('.ant-modal-confirm').last();
  await dialog.waitFor({ state: 'visible', timeout: 15000 });
  // 等「按下的這一個」關掉（0.10.11 起）：接著跳出的下一個確認窗（例如未指定團隊的提醒）會變成新的 .last()，不能拿它來等。
  const clicked = await dialog.elementHandle();
  await fillTypedConfirm(dialog);
  await dialog.locator('.ant-modal-confirm-btns button', { hasText: okText }).click();
  await clicked.waitForElementState('hidden', { timeout: 15000 }).catch(async (error) => {
    if (await clicked.evaluate((node) => node.isConnected).catch(() => false)) {
      throw error;
    }
  });
}

/** 若出現指定標題的確認窗就按下確定（例如分類未指定團隊的提醒）；沒出現就略過。 */
export async function confirmIfShown(page, okText, timeout = 1500) {
  const dialog = page.locator('.ant-modal-confirm').last();
  try {
    await dialog.waitFor({ state: 'visible', timeout });
  } catch {
    return false;
  }

  // 等「按下的這一個」關掉（0.10.16 起，同 confirm）：接著跳出的下一個確認窗會變成新的 .last()，不能拿它來等。
  const clicked = await dialog.elementHandle();
  await fillTypedConfirm(dialog);
  await dialog.locator('.ant-modal-confirm-btns button', { hasText: okText }).click();
  await clicked.waitForElementState('hidden', { timeout: 15000 }).catch(async (error) => {
    if (await clicked.evaluate((node) => node.isConnected).catch(() => false)) {
      throw error;
    }
  });
  return true;
}

/** 表單對話窗的欄位（依標籤找，例如「名稱」「描述」「代號」）。 */
export function formField(page, label) {
  return page.locator('.form-modal .ant-form-item', { has: page.locator('label', { hasText: label }) }).locator('input, textarea').first();
}

/** 按表單對話窗的「儲存」。 */
export async function submitForm(page) {
  await page.locator('.form-modal .ant-modal-footer button', { hasText: '儲存' }).click();
}

/**
 * 右下角的卡片（0.10.62 起分兩種）：錯誤與需要處理的警告是 AntDesign 通知（不自動關閉、可複製）；
 * 成功、資訊、提醒是自製提示卡 ToastHost（.app-toast，8 秒後消失）。新腳本一律用這幾個常數，不要再寫死選擇器。
 */
export const ERROR_NOTICE = '.ant-notification-notice';
/** 任一種右下角卡片（不確定結果是成功還是失敗時用）。 */
export const NOTICE = '.ant-notification-notice, .app-toast';
/** 兩種卡片的關閉鈕。 */
export const NOTICE_CLOSE = '.ant-notification-notice-close, .app-toast-close';

/** 沒被 markOldToasts 標成舊的卡片。 */
const FRESH_NOTICE = NOTICE.split(',').map((x) => `${x.trim()}:not([data-e2e-old])`).join(', ');

/**
 * 把畫面上現有的卡片標成舊的，之後 waitForToast 只認新跳出的（2026/12/13 起）。
 * 同一句的舊卡片還沒消失時（例如上一步的「修改成功」），不標的話 waitForToast 會馬上比到它，誤認這一步已經成功。
 */
export async function markOldToasts(page) {
  await page.locator(NOTICE).evaluateAll((nodes) => nodes.forEach((node) => node.setAttribute('data-e2e-old', '')));
}

/** 等右下角出現含指定文字的通知（不含 markOldToasts 標成舊的），回傳通知全文；逾時丟例外。 */
export async function waitForToast(page, text, timeout = 15000) {
  const toast = page.locator(FRESH_NOTICE, { hasText: text }).last();
  await toast.waitFor({ state: 'visible', timeout });
  return toast.innerText();
}

/**
 * 關掉所有右下角通知（錯誤通知不會自動消失）。每次按「目前的第一個」關閉鈕（2026/12/13 起）：
 * 以前先用 .all() 列出再逐一按，按掉一張後後面的位置就不存在，白等 30 秒；最後把滑鼠移開，免得停在卡片上讓倒數暫停（:hover）。
 */
export async function closeToasts(page) {
  for (let i = 0; i < 10; i++) {
    const close = page.locator(NOTICE_CLOSE).first();
    if (!(await close.count())) {
      break;
    }

    await close.click({ timeout: 2000 }).catch(() => {});
  }

  await page.mouse.move(0, 0);
}

/**
 * 新增一筆：按「新增」→ 填欄位 → 儲存 → 確認儲存 →（有的話）團隊提醒。
 * fields：{ 標籤: 值 }。回傳結果通知的文字（成功是「新增成功」）。
 */
export async function addRecord(page, fields, { expect = '新增成功', extraConfirm } = {}) {
  await clickToolbar(page, '新增');
  await page.locator('.form-modal').waitFor({ state: 'visible', timeout: 15000 });
  for (const [label, value] of Object.entries(fields)) {
    await formField(page, label).fill(value);
  }

  await markOldToasts(page);
  await submitForm(page);
  await confirm(page, '儲存');
  if (extraConfirm) {
    await confirmIfShown(page, extraConfirm);
  }

  return waitForToast(page, expect);
}

/** 修改一筆：按該列的「修改」→ 改欄位 → 儲存 → 確認。 */
export async function editRecord(page, rowText, fields, { expect = '修改成功', extraConfirm } = {}) {
  await clickRowAction(page, rowText, '修改');
  await page.locator('.form-modal').waitFor({ state: 'visible', timeout: 15000 });
  for (const [label, value] of Object.entries(fields)) {
    await formField(page, label).fill(value);
  }

  await markOldToasts(page);
  await submitForm(page);
  await confirm(page, '儲存');
  if (extraConfirm) {
    await confirmIfShown(page, extraConfirm);
  }

  return waitForToast(page, expect);
}

/**
 * 複製一筆（0.10.64 起）：按該列的「複製」→ 等視窗帶入範本 → 填 fields（例如改名，避免和原本那筆混在一起）→ 儲存 → 確認儲存。
 * 回傳視窗帶入的 label 欄位原值（應為「原名稱 - 複本」）。
 */
export async function copyRecord(page, rowText, fields = {}, { label = '名稱', expect = '新增成功', extraConfirm } = {}) {
  await clickRowAction(page, rowText, '複製');
  await page.locator('.form-modal').waitFor({ state: 'visible', timeout: 15000 });
  // 先開窗再讀（窗內是骨架）：等欄位帶入範本內容。
  const field = formField(page, label);
  let prefilled = '';
  for (let i = 0; i < 150 && !prefilled; i++) {
    prefilled = await field.inputValue().catch(() => '');
    if (!prefilled) {
      await page.waitForTimeout(100);
    }
  }

  for (const [name, value] of Object.entries(fields)) {
    await formField(page, name).fill(value);
  }

  await markOldToasts(page);
  await submitForm(page);
  await confirm(page, '儲存');
  if (extraConfirm) {
    await confirmIfShown(page, extraConfirm);
  }

  await waitForToast(page, expect);
  return prefilled;
}

/** 關掉表單對話窗（按右上角 ✕；有未儲存變更時選「放棄變更」）。Esc 要焦點在對話窗裡才有效，所以不用它。 */
export async function closeForm(page) {
  await page.locator('.form-modal .ant-modal-close').click();
  await confirmIfShown(page, '放棄變更', 1000);
  await page.locator('.form-modal').waitFor({ state: 'hidden', timeout: 15000 });
}

export async function deleteRecord(page, rowText) {
  await clickRowAction(page, rowText, '刪除');
  await markOldToasts(page);
  await confirm(page, '刪除');
  return waitForToast(page, '刪除');
}

export async function restoreRecord(page, rowText) {
  await clickRowAction(page, rowText, '還原');
  await markOldToasts(page);
  await confirm(page, '還原');
  return waitForToast(page, '還原');
}

export async function purgeRecord(page, rowText) {
  await clickRowAction(page, rowText, '永久刪除');
  await markOldToasts(page);
  await confirm(page, '永久刪除');
  return waitForToast(page, '永久刪除');
}

/** 目前表格上看得到的列文字。 */
export async function rowTexts(page) {
  return page.locator('.ant-table-row').allInnerTexts();
}

/** 收集頁面錯誤與 Blazor 的未處理例外（錯誤列 #blazor-error-ui）。 */
export function watchErrors(page) {
  const errors = [];
  page.on('pageerror', (e) => errors.push(`pageerror: ${e.message}`));
  page.on('console', (m) => {
    if (m.type() === 'error' && /Unhandled exception|crit:/i.test(m.text())) {
      errors.push(`console: ${m.text().slice(0, 300)}`);
    }
  });
  return errors;
}

/**
 * 按確認窗的「儲存」；未指定團隊時緊接著會跳「確認團隊設定」，按「仍要儲存」。
 * 兩個確認窗前後緊接，不能用 confirm() 等第一個關掉。（2026/11/26 第四批整併起（腳本不隨網站發佈、不升版）由 m04-projects、m05-admin 移來）
 */
export async function confirmSave(page) {
  await page.locator('.ant-modal-confirm .ant-modal-confirm-btns button', { hasText: /^\s*儲\s*存\s*$/ }).last().click();
  const team = page.locator('.ant-modal-confirm', { hasText: '確認團隊設定' });
  try {
    await team.waitFor({ state: 'visible', timeout: 2000 });
  } catch {
    return;
  }

  await team.locator('.ant-modal-confirm-btns button', { hasText: '仍要儲存' }).click();
  await team.waitFor({ state: 'hidden', timeout: 15000 });
}
