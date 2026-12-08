// Optional local browser smoke check. Requires an already installed Playwright module.
const fs = require('fs');
const assert = require('node:assert/strict');
const os = require('os');
const path = require('path');
const { chromium } = require(process.env.RENTAL_UI_PLAYWRIGHT_MODULE);
const base = process.env.RENTAL_UI_BASE_URL;
const source = fs.readFileSync('services/auth-service/Program.cs', 'utf8');
(async () => {
  const browser = await chromium.launch({ channel: 'msedge', headless: true });
  try {
    for (const [username, canManage] of [['admin', true], ['chutro', true], ['khachthue', false]]) {
      const password = source.match(new RegExp('Username\\s*=\\s*"' + username + '"[\\s\\S]*?HashPassword\\("([^"]+)"'))?.[1];
      assert.ok(password, 'Demo credentials unavailable');
      const context = await browser.newContext({ viewport: { width: 1440, height: 900 } });
      try {
        const page = await context.newPage();
        page.setDefaultTimeout(15000);
        const errors = [];
        page.on('pageerror', error => errors.push(error.message));
        await page.goto(new URL('/Auth/Login', base).href);
        await page.locator('[name="Username"]').fill(username);
        await page.locator('[name="Password"]').fill(password);
        await Promise.all([page.waitForURL(url => !url.pathname.startsWith('/Auth/Login'), { waitUntil: 'domcontentloaded' }), page.getByRole('button', { name: 'Đăng nhập', exact: true }).click()]);
        let response = await page.goto(new URL('/Contracts', base).href);
        assert.equal(response.status(), 200);
        assert.equal(await page.getByRole('link', { name: /Lập Hợp Đồng Mới/ }).count(), canManage ? 1 : 0);
        await page.goto(new URL('/Tenants', base).href);
        assert.equal(page.url().includes('AccessDenied'), !canManage);
        if (username === 'admin') {
          response = await page.goto(new URL('/Maintenance/Index', base).href);
          assert.equal(response.status(), 200);
          assert.equal(page.url().includes('AccessDenied'), false);
        }
        if (username === 'chutro') {
          response = await page.goto(new URL('/Profit/Index', base).href);
          assert.equal(response.status(), 200);
          assert.equal(await page.getByRole('heading', { name: 'Đối soát thương mại', exact: true }).count(), 1);
          assert.equal(await page.getByRole('alert').count(), 0);
        }
        if (username === 'admin') {
          response = await page.goto(new URL('/Contracts/Create', base).href);
          assert.equal(response.status(), 200);
        }
        await page.setViewportSize({ width: 390, height: 844 });
        await page.goto(new URL('/Contracts', base).href);
        assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth + 1), 'Mobile page overflows horizontally');
        const screenshot = path.join(os.tmpdir(), `rental-ui-smoke-${username}.png`);
        await page.screenshot({ path: screenshot, fullPage: true });
        assert.deepEqual(errors, []);
        console.log(`UI smoke passed: ${username}; screenshot: ${screenshot}`);
      } finally { await context.close(); }
    }
  } finally { await browser.close(); }
})().catch(error => { console.error(error.message); process.exitCode = 1; });
