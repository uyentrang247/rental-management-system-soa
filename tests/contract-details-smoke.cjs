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
    for (const username of ['admin','chutro','khachthue']) {
      const context = await browser.newContext();
      try {
        const page = await context.newPage();page.setDefaultTimeout(20000);
        const errors=[];page.on('pageerror',e=>errors.push(e.message));
        const password=source.match(new RegExp('Username\\s*=\\s*"'+username+'"[\\s\\S]*?HashPassword\\("([^"]+)"'))?.[1];
        assert.ok(password);
        await page.goto(new URL('/Auth/Login',base).href);
        await page.locator('[name="Username"]').fill(username);await page.locator('[name="Password"]').fill(password);
        await Promise.all([page.waitForURL(u=>!u.pathname.includes('/Auth/Login')),page.getByRole('button',{name:'Đăng nhập',exact:true}).click()]);
        await page.goto(new URL('/Contracts?status=ACTIVE',base).href);
        await page.getByRole('link',{name:'Xem chi tiết',exact:true}).first().click();
        for (const width of [320,390,768,1440]) {
          await page.setViewportSize({width,height:900});
          assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+1),'Contract details overflow at '+width);
          const heading=await page.locator('.contract-details-heading').boundingBox();
          assert.ok(heading.width>=200,'Contract heading squeezed at '+width);
          const back=await page.getByRole('link',{name:'Danh sách',exact:true}).boundingBox();
          assert.ok(back.height<=70,'Back button stretched vertically at '+width);
          assert.equal(await page.locator('#contractTermination').count(),0);
          assert.equal(await page.locator('a[href*="/Contracts/Terminate"]').count(),username==='chutro'?1:0);
          assert.equal(await page.locator('#contractSettlement').count(),1,'Missing deposit settlement table');
          if(username==='khachthue'){
            assert.equal(await page.locator('form[action*="AddMember"],form[action*="RemoveMember"],form[action*="SaveHandover"]').count(),0);
          }
          if(width===390 || width===1440) await page.screenshot({path:path.join(os.tmpdir(),`contract-details-${username}-${width}.png`),fullPage:true});
        }
        if(username==='chutro'){
          await page.locator('a[href*="/Contracts/Terminate"]').first().click();
          for (const width of [320,390,768,1440]) {
            await page.setViewportSize({width,height:900});
            assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+1),'Terminate page overflow at '+width);
            const fields=page.locator('#contractTermination input:not([type=hidden]),#contractTermination textarea');
            assert.equal(await fields.count(),5);
            for(const field of await fields.all()){
              const box=await field.boundingBox();assert.ok(box.width>=120,'Termination field too narrow');
              assert.ok(await field.evaluate(e=>e.labels.length>0),'Missing field label');
            }
            if(width<768){
              const date=await page.locator('#contractReturnDate').boundingBox();
              const damage=await page.locator('#contractDamage').boundingBox();
              assert.ok(damage.y>date.y+date.height,'Mobile fields must stack');
            }
            if(width===390 || width===1440) await page.screenshot({path:path.join(os.tmpdir(),`contract-terminate-${width}.png`),fullPage:true});
          }
        }
        if(username!=='khachthue'){
          await page.goto(new URL('/Contracts?status=DRAFT',base).href);
          await page.getByRole('link',{name:'Xem chi tiết',exact:true}).first().click();
          assert.equal(await page.locator('#contractTermination').count(),0);
          assert.equal(await page.locator('form[action*="Activate"]').count(),1);
        }
        assert.deepEqual(errors,[]);console.log(username+': contract detail desktop/mobile and controls PASS');
      }finally{await context.close();}
    }
  }finally{await browser.close();}
})().catch(e=>{console.error(e.stack);process.exitCode=1});
