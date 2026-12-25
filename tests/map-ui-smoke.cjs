// Chrome UI Automation Test voi GIAO DIEN LIVE TEST RUNNER (HUD) hien truc tiep tren Chrome.
// Cach chay:
//   node tests/map-ui-smoke.cjs
// Tuy chon:
//   $env:RENTAL_UI_HOLD_MS="10000"; node tests/map-ui-smoke.cjs  (giu cua so Chrome mo 10s sau khi pass)
const fs = require('node:fs');
const assert = require('node:assert/strict');

function loadPlaywright() {
  const candidates = [
    process.env.RENTAL_UI_PLAYWRIGHT_MODULE,
    'playwright-core',
    'playwright'
  ].filter(Boolean);

  for (const mod of candidates) {
    try {
      return require(mod);
    } catch (_) {
      // Thu module tiep theo
    }
  }
  throw new Error('Chua co playwright-core. Chay lenh: npm install --no-save playwright-core');
}

const { chromium } = loadPlaywright();
const baseUrl = process.env.RENTAL_UI_BASE_URL || 'http://localhost:5000';
const headless = process.env.RENTAL_UI_HEADLESS === '1';
const holdMs = Number(process.env.RENTAL_UI_HOLD_MS || 6000);
const pause = (ms) => new Promise(resolve => setTimeout(resolve, headless ? 0 : ms));

const STEPS = [
  { id: 1, title: 'Tải bản đồ & dữ liệu nhà trọ mẫu', status: 'pending', detail: '' },
  { id: 2, title: 'Bật "Chọn trên map" & click điểm 1 → tự lấy địa chỉ', status: 'pending', detail: '' },
  { id: 3, title: 'Click điểm 2 trên map → tự đổi địa chỉ tìm kiếm', status: 'pending', detail: '' },
  { id: 4, title: 'Gõ từ khóa "Đại học Quy Nhơn" & bấm Tìm', status: 'pending', detail: '' },
  { id: 5, title: 'Test dữ liệu mẫu (ĐH FPT, BV Đa khoa, Siêu thị GO!)', status: 'pending', detail: '' },
  { id: 6, title: 'Mở popup phòng → nhập form Đăng ký chờ & gửi', status: 'pending', detail: '' },
  { id: 7, title: 'Đăng nhập chủ trọ → kiểm tra Giá 3.500.000 & Cọc 3.520.000', status: 'pending', detail: '' }
];

async function renderHud(page, summaryText = '') {
  if (headless) return;
  const passedCount = STEPS.filter(s => s.status === 'pass').length;
  const failedCount = STEPS.filter(s => s.status === 'fail').length;
  const percent = Math.round((passedCount / STEPS.length) * 100);

  await page.evaluate(({ steps, passedCount, failedCount, percent, summaryText }) => {
    let hud = document.getElementById('__autoTestHud');
    if (!hud) {
      hud = document.createElement('div');
      hud.id = '__autoTestHud';
      Object.assign(hud.style, {
        position: 'fixed',
        right: '16px',
        bottom: '16px',
        width: '410px',
        maxWidth: 'calc(100vw - 32px)',
        background: 'rgba(15, 23, 42, 0.94)',
        color: '#f8fafc',
        borderRadius: '14px',
        border: '1px solid rgba(99, 102, 241, 0.55)',
        boxShadow: '0 20px 45px rgba(2, 6, 23, 0.55)',
        fontFamily: 'system-ui, -apple-system, Segoe UI, sans-serif',
        fontSize: '13px',
        zIndex: '2147483647',
        pointerEvents: 'none',
        overflow: 'hidden',
        backdropFilter: 'blur(8px)'
      });
      document.body.appendChild(hud);
    }

    const esc = (s) => String(s || '')
      .replace(/&/g, '&amp;')
      .replace(/</g, '&lt;')
      .replace(/>/g, '&gt;');

    const rowsHtml = steps.map(s => {
      const icon = s.status === 'pass' ? '✅'
        : s.status === 'fail' ? '❌'
        : s.status === 'running' ? '🔄'
        : '⏳';
      const bg = s.status === 'running' ? 'rgba(99, 102, 241, 0.22)'
        : s.status === 'pass' ? 'rgba(16, 185, 129, 0.10)'
        : s.status === 'fail' ? 'rgba(239, 68, 68, 0.20)'
        : 'transparent';
      const titleColor = s.status === 'pending' ? '#94a3b8' : '#f8fafc';
      const detailHtml = s.detail
        ? `<div style="font-size:11.5px;color:#cbd5e1;margin-top:2px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis;">${esc(s.detail)}</div>`
        : '';
      return `
        <div style="display:flex;gap:8px;align-items:flex-start;padding:6px 10px;border-radius:8px;background:${bg};margin-bottom:4px;">
          <span style="line-height:1.3;">${icon}</span>
          <div style="min-width:0;flex:1;">
            <div style="font-weight:600;color:${titleColor};line-height:1.3;">${s.id}. ${esc(s.title)}</div>
            ${detailHtml}
          </div>
        </div>`;
    }).join('');

    const badgeColor = failedCount > 0 ? '#ef4444' : (passedCount === steps.length ? '#10b981' : '#6366f1');
    const footerHtml = summaryText
      ? `<div style="padding:8px 12px;background:${failedCount > 0 ? '#991b1b' : '#065f46'};color:#fff;font-weight:700;text-align:center;font-size:13px;">${esc(summaryText)}</div>`
      : '';

    hud.innerHTML = `
      <div style="padding:10px 14px;background:rgba(30, 41, 59, 0.95);display:flex;justify-content:space-between;align-items:center;border-bottom:1px solid rgba(148,163,184,0.2);">
        <div style="font-weight:700;font-size:13.5px;">🤖 TEST AUTOMATION LIVE</div>
        <span style="background:${badgeColor};color:#fff;padding:2px 9px;border-radius:999px;font-weight:700;font-size:11.5px;">${passedCount}/${steps.length} PASS</span>
      </div>
      <div style="height:4px;background:#1e293b;">
        <div style="height:100%;width:${percent}%;background:linear-gradient(90deg,#6366f1,#10b981);transition:width 0.3s ease;"></div>
      </div>
      <div style="padding:10px 10px 6px 10px;">
        ${rowsHtml}
      </div>
      ${footerHtml}
    `;
  }, { steps: STEPS, passedCount, failedCount, percent, summaryText });
}

async function runStep(page, stepId, fn) {
  const step = STEPS.find(s => s.id === stepId);
  step.status = 'running';
  step.detail = 'Đang thực hiện...';
  await renderHud(page);
  console.log(`[${stepId}/${STEPS.length}] ${step.title}`);

  try {
    const detail = await fn((liveDetail) => {
      step.detail = liveDetail;
      return renderHud(page);
    });
    step.status = 'pass';
    step.detail = detail || 'Thành công';
    await renderHud(page);
    console.log(`  -> PASS: ${step.detail}`);
  } catch (err) {
    step.status = 'fail';
    step.detail = err.message;
    await renderHud(page, `❌ THẤT BẠI TẠI BƯỚC ${stepId}`);
    throw err;
  }
}

(async () => {
  const browser = await chromium.launch({
    channel: 'chrome',
    headless,
    slowMo: headless ? 0 : 650
  });

  try {
    const context = await browser.newContext({ viewport: { width: 1440, height: 900 } });
    const page = await context.newPage();
    page.setDefaultTimeout(25000);

    const pageErrors = [];
    page.on('pageerror', err => pageErrors.push(err.message));

    // ================= BUOC 1 =================
    const resp = await page.goto(new URL('/Rooms/Map', baseUrl).href, { waitUntil: 'networkidle' });
    assert.equal(resp.status(), 200, 'Trang /Rooms/Map khong tra ve HTTP 200');
    await renderHud(page);

    await runStep(page, 1, async () => {
      await page.locator('.branch-map-card').first().waitFor({ state: 'visible' });
      const initialCount = await page.locator('.branch-map-card').count();
      assert.ok(initialCount >= 4, `Mong doi it nhat 4 nha tro, hien tai co ${initialCount}`);
      await pause(800);
      return `Đã tải ${initialCount} nhà trọ có tọa độ trên bản đồ`;
    });

    // ================= BUOC 2 =================
    const mapBox = await page.locator('#leafletMap').boundingBox();
    assert.ok(mapBox, 'Khong tim thay khung ban do #leafletMap');

    await runStep(page, 2, async (update) => {
      await page.locator('#mapPickModeBtn').click();
      await page.waitForFunction(() =>
        document.getElementById('leafletMap')?.classList.contains('leaflet-pick-mode')
      );
      await update('Đang bấm điểm thứ 1 trên bản đồ...');

      const reverse1 = page.waitForResponse(
        r => r.url().includes('/Rooms/ReverseGeocode') && r.status() === 200
      );
      await page.mouse.click(mapBox.x + mapBox.width * 0.52, mapBox.y + mapBox.height * 0.48);
      await reverse1;

      await page.waitForFunction(() => {
        const val = document.getElementById('locationSearchInput')?.value || '';
        return val.length > 0 && !val.startsWith('Đang lấy địa chỉ');
      });

      const address1 = await page.locator('#locationSearchInput').inputValue();
      const banner1 = await page.locator('#activeLocationLabel').innerText();
      assert.ok(address1.length > 5, 'Thanh tim kiem phai tu dong co dia chi');
      assert.equal(banner1.trim(), address1.trim());
      await pause(1000);
      return `Địa chỉ: ${address1}`;
    });

    // ================= BUOC 3 =================
    await runStep(page, 3, async (update) => {
      await update('Đang bấm điểm thứ 2 trên bản đồ...');
      const reverse2 = page.waitForResponse(
        r => r.url().includes('/Rooms/ReverseGeocode') && r.status() === 200
      );
      await page.mouse.click(mapBox.x + mapBox.width * 0.35, mapBox.y + mapBox.height * 0.35);
      await reverse2;

      await page.waitForFunction(() => {
        const val = document.getElementById('locationSearchInput')?.value || '';
        return val.length > 0 && !val.startsWith('Đang lấy địa chỉ');
      });

      const address2 = await page.locator('#locationSearchInput').inputValue();
      await pause(1000);
      return `Đổi sang: ${address2}`;
    });

    // ================= BUOC 4 =================
    await runStep(page, 4, async (update) => {
      await update('Đang gõ "Đại học Quy Nhơn" vào thanh tìm kiếm...');
      await page.locator('#locationSearchInput').fill('');
      await page.locator('#locationSearchInput').type('Đại học Quy Nhơn', { delay: headless ? 0 : 60 });
      await page.locator('#searchLocationBtn').click();
      await page.waitForFunction(() => !document.getElementById('activeLocationBanner')?.classList.contains('d-none'));
      const found = await page.locator('#locationSearchInput').inputValue();
      await pause(1000);
      return `Tìm thấy: ${found}`;
    });

    // ================= BUOC 5 =================
    await runStep(page, 5, async (update) => {
      await update('Kiểm tra khu vực ĐH FPT Quy Nhơn...');
      await page.getByRole('button', { name: 'ĐH FPT Quy Nhơn' }).click();
      await page.waitForFunction(() =>
        (document.getElementById('branchListContainer')?.innerText || '').includes('ĐH FPT')
      );
      await pause(700);

      await update('Kiểm tra khu vực BV Đa khoa Bình Định...');
      await page.getByRole('button', { name: 'BV Đa khoa Bình Định' }).click();
      await page.waitForFunction(() =>
        (document.getElementById('branchListContainer')?.innerText || '').includes('Nguyễn Huệ')
      );
      await pause(700);

      await update('Kiểm tra khu vực Siêu thị GO! / Bến xe...');
      await page.getByRole('button', { name: 'Siêu thị GO! / Bến xe' }).click();
      await page.waitForFunction(() =>
        (document.getElementById('branchListContainer')?.innerText || '').includes('Vũng Chua')
      );
      await pause(700);
      return 'Cả 3 khu vực đều khớp dữ liệu nhà trọ test';
    });

    // ================= BUOC 6 =================
    await runStep(page, 6, async (update) => {
      await page.locator('.branch-map-card').first().click();
      await page.locator('.leaflet-popup-content').waitFor({ state: 'visible' });
      await pause(600);

      const waitlistBtn = page.locator('.leaflet-popup-content button', { hasText: 'Đăng ký chờ' }).first();
      if (await waitlistBtn.count() === 0) {
        return 'Bỏ qua (đang ở trạng thái đã đăng nhập)';
      }

      await waitlistBtn.click();
      await page.locator('#mapWaitlistModal').waitFor({ state: 'visible' });

      const uniquePhone = '0905' + String(Date.now()).slice(-6);
      await update(`Đang nhập dữ liệu test (SĐT ${uniquePhone})...`);
      await page.locator('#mapWlFullName').type('Nguyễn Văn Test Map', { delay: headless ? 0 : 35 });
      await page.locator('#mapWlPhone').type(uniquePhone, { delay: headless ? 0 : 35 });
      await page.locator('#mapWlEmail').type('testmap@qnu.edu.vn', { delay: headless ? 0 : 25 });
      await page.locator('#mapWlNote').type('Test tự động chọn địa chỉ từ bản đồ.', { delay: headless ? 0 : 20 });
      await pause(600);

      await page.locator('#mapWaitlistForm button[type="submit"]').click();
      await page.locator('#mapWaitlistModal').waitFor({ state: 'hidden' });
      await pause(700);
      return `Đã gửi Đăng ký chờ thành công (SĐT: ${uniquePhone})`;
    });

    // ================= BUOC 7 =================
    await runStep(page, 7, async (update) => {
      const authSource = fs.readFileSync('services/auth-service/Program.cs', 'utf8');
      const chutroPassword = authSource.match(/Username\s*=\s*"chutro"[\s\S]*?HashPassword\("([^"]+)"/)?.[1];
      assert.ok(chutroPassword, 'Khong doc duoc mat khau demo cua chutro');

      await page.goto(new URL('/Auth/Login', baseUrl).href, { waitUntil: 'domcontentloaded' });
      await renderHud(page);
      await update('Đang đăng nhập tài khoản chutro...');
      await page.locator('[name="Username"]').fill('chutro');
      await page.locator('[name="Password"]').fill(chutroPassword);
      await Promise.all([
        page.waitForURL(url => !url.pathname.startsWith('/Auth/Login'), { waitUntil: 'domcontentloaded' }),
        page.getByRole('button', { name: 'Đăng nhập', exact: true }).click()
      ]);

      await page.goto(new URL('/Rooms', baseUrl).href, { waitUntil: 'networkidle' });
      await renderHud(page);
      await update('Đang mở form Thêm phòng & nhập 3.500.000 / 3.520.000...');
      await page.locator('button[onclick="openRoomModal()"]').first().click();
      await page.locator('#roomModal').waitFor({ state: 'visible' });

      await page.locator('#roomCode').type('P999-TEST', { delay: headless ? 0 : 35 });
      await page.locator('#roomName').type('Phòng Test Step 1', { delay: headless ? 0 : 35 });
      await page.locator('#roomBasePrice').fill('3500000');
      await page.locator('#roomDeposit').fill('3520000');
      await page.locator('#roomArea').fill('25');

      const validity = await page.evaluate(() => ({
        priceValid: document.getElementById('roomBasePrice').checkValidity(),
        depositValid: document.getElementById('roomDeposit').checkValidity(),
        priceStep: document.getElementById('roomBasePrice').getAttribute('step'),
        depositStep: document.getElementById('roomDeposit').getAttribute('step')
      }));
      assert.equal(validity.priceStep, '1');
      assert.equal(validity.depositStep, '1');
      assert.equal(validity.priceValid, true, 'Gia thue 3.500.000 phai hop le');
      assert.equal(validity.depositValid, true, 'Tien coc 3.520.000 phai hop le');
      return 'Giá 3.500.000 & Cọc 3.520.000 đều hợp lệ (step="1")';
    });

    assert.deepEqual(pageErrors, [], `Co loi JS tren trang: ${pageErrors.join('; ')}`);
    await renderHud(page, `🎉 HOÀN TẤT: ${STEPS.length}/${STEPS.length} TEST PASSED`);
    console.log(`PASSED! Tat ca ${STEPS.length}/${STEPS.length} buoc test thanh cong.`);
    await pause(holdMs);
  } finally {
    await browser.close();
  }
})().catch(err => {
  console.error('FAILED:', err.message);
  process.exitCode = 1;
});
