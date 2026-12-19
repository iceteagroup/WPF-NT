// Usage: NODE_PATH=$(npm root -g) node samples/NorthwindDashboard/tools/reference-screenshots.js (Playwright, chromium).
// Reference screenshots of the live Wisej app at phone and tablet sizes.
// Navigates at desktop width (sidebar with text), then resizes to the target viewport (Wisej switches profiles on resize).
const { chromium } = require('playwright');
const views = ['Overview', 'Sales', 'Orders', 'Fulfillment', 'Products', 'Customers', 'Team'];
const sizes = { phone: [412, 915], tablet: [1024, 768] };

(async () => {
  const browser = await chromium.launch({ args: ['--ignore-certificate-errors'] });
  for (const [name, [w, h]] of Object.entries(sizes)) {
    const page = await browser.newPage({ viewport: { width: 1600, height: 1000 }, ignoreHTTPSErrors: true });
    await page.goto('https://northwind-dashboard.wisej.app', { waitUntil: 'networkidle', timeout: 120000 });
    await page.waitForTimeout(4000);
    let i = 1;
    for (const view of views) {
      await page.setViewportSize({ width: 1600, height: 1000 });
      await page.waitForTimeout(1500);
      try {
        await page.getByText(view, { exact: true }).first().click({ timeout: 5000 });
      } catch (e) { console.log('nav failed', view, e.message.split('\n')[0]); }
      await page.waitForTimeout(1500);
      await page.setViewportSize({ width: w, height: h });
      await page.waitForTimeout(2500);
      const file = `/home/user/northwind-ref/${name}/${String(i++).padStart(2, '0')}-${view}.png`;
      await page.screenshot({ path: file });
      if (name === 'phone') await page.screenshot({ path: file.replace('.png', '-full.png'), fullPage: true });
      console.log(file);
    }
    await page.close();
  }
  await browser.close();
})();
