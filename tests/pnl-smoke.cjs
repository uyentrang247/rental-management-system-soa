const fs = require('fs');
const assert = require('node:assert/strict');
const path = require('path');
const os = require('os');
const { chromium } = require(process.env.RENTAL_UI_PLAYWRIGHT_MODULE);
const base = process.env.RENTAL_UI_BASE_URL;
const source = fs.readFileSync('services/auth-service/Program.cs', 'utf8');
(async () => {
  const browser = await chromium.launch({ channel: 'msedge', headless: true });
  const errors = [];
  async function login(username) {
    const context = await browser.newContext({ viewport: { width: 1440, height: 1000 } });
    const page = await context.newPage();
    page.setDefaultTimeout(20000);
    page.on('pageerror', e => errors.push(e.message));
    const password = source.match(new RegExp('Username\\s*=\\s*"' + username + '"[\\s\\S]*?HashPassword\\("([^"]+)"'))?.[1];
    assert.ok(password);
    await page.goto(new URL('/Auth/Login', base).href);
    await page.locator('[name="Username"]').fill(username);
    await page.locator('[name="Password"]').fill(password);
    await Promise.all([page.waitForURL(u => !u.pathname.includes('/Auth/Login')), page.getByRole('button', { name: 'Đăng nhập', exact: true }).click()]);
    return page;
  }
  try {
    const owner = await login('chutro');
    await owner.goto(new URL('/SupplierExpenses', base).href);
    await owner.locator('#supplierName').fill('NCC Sprint2 UI');
    await owner.locator('#amount').fill('120000');
    await owner.getByRole('button', { name: 'Lưu khoản chi', exact: true }).click();
    let row = owner.locator('tr', { hasText: 'NCC Sprint2 UI' });
    await row.getByRole('link', { name: 'Sửa', exact: true }).click();
    await owner.locator('[name="amount"]').fill('180000');
    await owner.getByRole('button', { name: 'Lưu thay đổi', exact: true }).click();
    row = owner.locator('tr', { hasText: 'NCC Sprint2 UI' });
    assert.match(await row.innerText(), /180[,.]000/);
    owner.once('dialog', d => d.accept());
    await row.getByRole('button', { name: 'Xóa', exact: true }).click();
    await owner.waitForLoadState('networkidle');
    assert.equal(await owner.locator('tr', { hasText: 'NCC Sprint2 UI' }).count(), 0);
    const csrf = await owner.request.post(new URL('/SupplierExpenses/Delete', base).href, { form: { id: '1', period: '2026-12' } });
    assert.equal(csrf.status(), 400);
    await owner.goto(new URL('/Commerce', base).href);
    await owner.locator('details summary').click();
    const product = owner.locator('form', { has: owner.getByRole('button', { name: 'Thêm', exact: true }) });
    await product.locator('[name="name"]').fill('Nước thử Sprint2');
    await product.locator('[name="unitPrice"]').fill('30000');
    await product.locator('[name="costPrice"]').fill('20000');
    await product.locator('[name="stockQuantity"]').fill('5');
    await product.getByRole('button', { name: 'Thêm', exact: true }).click();
    const tenant = await login('khachthue');
    await tenant.goto(new URL('/Commerce', base).href);
    const select = tenant.locator('#contractId');
    if (await select.count() && !(await select.inputValue())) {
      const value = await select.locator('option').nth(1).getAttribute('value');
      await select.selectOption(value);
      await tenant.getByRole('button', { name: 'Xem danh mục', exact: true }).click();
    }
    const order = tenant.locator('form', { has: tenant.getByRole('heading', { name: 'Nước thử Sprint2', exact: true }) });
    await order.getByRole('button', { name: 'Đặt hàng', exact: true }).click();
    await owner.goto(new URL('/Commerce', base).href);
    owner.once('dialog', d => d.accept());
    await owner.getByRole('button', { name: 'Xác nhận đã thu', exact: true }).first().click();
    await owner.goto(new URL('/Profit', base).href);
    assert.equal(await owner.getByRole('alert').count(), 0);
    assert.equal((await owner.locator('#pnlServices').innerText()).replace(/\D/g, ''), '30000');
    assert.equal((await owner.locator('#pnlExpenses').innerText()).replace(/\D/g, ''), '20000');
    assert.equal((await owner.locator('#pnlNet').innerText()).replace(/\D/g, ''), '10000');
    assert.equal(await owner.locator('.pnl-chart a').count(), 12);
    assert.deepEqual(await owner.locator('.pnl-chart text').allTextContents(), Array.from({length:12}, (_,i) => 'T' + (i+1)));
    await owner.locator('.pnl-chart a').first().click();
    await owner.waitForURL(u => u.searchParams.get('month') === '1');
    assert.equal(await owner.locator('#pnlMonth').inputValue(), '1');
    await owner.goto(new URL('/Profit', base).href);
    await owner.screenshot({ path: path.join(os.tmpdir(), 'rental-pnl-desktop.png'), fullPage: true });
    await owner.setViewportSize({ width: 390, height: 844 });
    assert.ok(await owner.evaluate(() => document.documentElement.scrollWidth <= innerWidth + 1), 'P&L overflows mobile');
    await owner.screenshot({ path: path.join(os.tmpdir(), 'rental-pnl-mobile.png'), fullPage: true });
    const other = await login('chutro2');
    await other.goto(new URL('/Profit', base).href);
    assert.equal((await other.locator('#pnlServices').innerText()).replace(/\D/g, ''), '0');
    const admin = await login('admin');
    for (const page of [admin, tenant]) {
      await page.goto(new URL('/Profit', base).href);
      assert.ok(page.url().includes('AccessDenied'));
      await page.goto(new URL('/SupplierExpenses', base).href);
      assert.ok(page.url().includes('AccessDenied'));
    }
    assert.deepEqual(errors, []);
    console.log('P&L UI passed: expense CRUD, receipt, snapshot cost, owner isolation, RBAC, CSRF, desktop/mobile');
  } finally { await browser.close(); }
})().catch(error => { console.error(error.stack); process.exitCode = 1; });
