// Usage: NODE_PATH=$(npm root -g) node samples/NorthwindDashboard/tools/reference-screenshots.js (Playwright, chromium).
const { chromium } = require('playwright');
(async () => {
  const browser = await chromium.launch();
  for (const [name, w, h] of [['phone', 412, 915], ['tablet', 1024, 768]]) {
    const page = await browser.newPage({ viewport: { width: 1600, height: 1000 } });
    await page.goto('https://northwind-dashboard.wisej.app', { waitUntil: 'networkidle', timeout: 120000 });
    await page.waitForTimeout(3000);
    await page.getByText('Orders', { exact: true }).first().click();
    await page.waitForTimeout(2000);
    await page.setViewportSize({ width: w, height: h });
    await page.waitForTimeout(2000);
    await page.getByText('#11077').first().dblclick();
    await page.waitForTimeout(2500);
    await page.screenshot({ path: `/home/user/northwind-ref/${name}/08-OrderDialog.png` });
    await page.close();
  }
  await browser.close();
})();
