// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.
//
// Assistive technologies in the page (docs/ACCESSIBILITY.md, "Browser") on samples/HelloWasm?a11ytest
// (AccessibilityWindow.cs), with and without JavaScript Promise Integration: the button that turns the elements on, the
// roles, names, values and states Chromium computes from them (what a screen reader gets), the focus that follows WPF's,
// typing through the text field that stands for a text box, the click and the focus of an assistive technology, a menu, a
// modal message box, a spoken notification, and turning it off again.
//
//   node eng/WPF-NT/wasm/accessibility.js <published wwwroot> [screenshot folder]
//
// Exit code: the number of failed checks.
'use strict';

const path = require('path');
const { open, close, until: wait, shot } = require('./page.js');

async function run(session, shots) {
  const { page, lines } = session;
  let failed = 0;
  const check = (ok, text) => {
    console.log(`${ok ? 'PASS' : 'FAIL'} ${session.name}: ${text}`);
    failed += ok ? 0 : 1;
  };
  const until = async (test, text) => {
    for (let i = 0; i < 40; i++) {
      if (await test().catch(() => false)) {
        check(true, text);
        return;
      }

      await page.waitForTimeout(50);
    }

    check(false, text);
  };
  const said = (text) => until(async () => lines.includes(`WPFNT-A11Y ${text}`), `the application says ${text}`);
  // As a screen reader clicks: a click event without a pointer.
  const press = (role, name, options) => page.getByRole(role, { name, exact: true, ...options }).evaluate((el) => el.click());
  const focused = (name, role) => until(() => page.evaluate(([n, r]) => {
    const el = document.activeElement;
    return el.getAttribute('aria-label') === n && (!r || el.getAttribute('role') === r);
  }, [name, role]), `the focus is on "${name}"`);
  const client = await page.context().newCDPSession(page);
  /** The accessibility properties Chromium gives to assistive technologies. */
  const ax = async (role, name) => {
    const { nodes } = await client.send('Accessibility.getFullAXTree');
    const node = nodes.find((n) => !n.ignored && n.role?.value === role && n.name?.value === name);
    return node && { value: node.value?.value, description: node.description?.value, ...Object.fromEntries((node.properties ?? []).map((p) => [p.name, p.value.value])) };
  };

  check(await page.locator('[data-a11y-node]').count() === 0, 'no element before accessibility is turned on');
  check(/screen reader/.test(await page.locator('#wpf-nt-input').getAttribute('aria-label')), 'the text field says how to turn it on');
  await press('button', 'Turn on accessibility');
  await until(async () => await page.getByRole('button', { name: 'Open dialog' }).count() === 1, 'the elements are there');
  await focused('Name');

  // Roles, names, values, states.
  const tree = {
    'textbox/Password': {}, 'textbox/Notes': {}, 'checkbox/Subscribe': { checked: 'false' }, 'radio/Small': { checked: 'true' },
    'radio/Large': { checked: 'false' }, 'combobox/Color': { value: 'Red', expanded: false }, 'combobox/City': {}, 'slider/Volume': { value: 40, valuemax: 100 },
    'progressbar/Progress': { value: 25 }, 'button/Open dialog': {}, 'button/Not available': { disabled: true }, 'listbox/Fruits': {}, 'option/Fruit 3': { selected: false },
    'tree/Folders': {}, 'treeitem/Documents': { level: 1, expanded: false }, 'grid/Orders': {}, 'columnheader/Customer': {}, 'gridcell/Adams': {},
    'tab/General': { selected: true }, 'tab/Details': { selected: false }, 'tabpanel/General': {}, 'link/More information': {}, 'menubar/': {}, 'menuitem/File': {},
  };
  for (const [key, expected] of Object.entries(tree)) {
    const [role, name] = [key.slice(0, key.indexOf('/')), key.slice(key.indexOf('/') + 1)];
    const node = await ax(role, name);
    const wrong = node ? Object.entries(expected).filter(([k, v]) => node[k] !== v).map(([k]) => `${k}=${node[k]}`) : ['missing'];
    check(wrong.length === 0, `${key} ${wrong.join(' ')}`);
  }

  check(await page.locator('[role=textbox][aria-label=Notes]').textContent() === 'First line\nSecond line', 'the text of a multiline text box');
  check(await page.getByText('Nothing saved').count() === 1, 'static text');
  check((await ax('textbox', 'Name'))?.description === 'First and last name', 'the description of the focused text box');
  // Typing in the text box: the page's text field has its text and caret.
  await page.keyboard.type('Ada');
  await said('name=Ada');
  await page.keyboard.press('ArrowLeft');
  await until(() => page.evaluate(() => { const i = document.activeElement; return i.value === 'Ada' && i.selectionStart === 2; }), 'the caret follows the arrow key');
  await page.keyboard.press('Backspace');
  await said('name=Aa');

  // Tab: the password (not spoken), the notes, the check box with Space.
  await page.keyboard.press('Tab');
  await focused('Password');
  check(await page.evaluate(() => document.activeElement.type) === 'password', 'a password field for a password');
  await page.keyboard.type('x1');
  await said('password=x1');
  check(!(await page.evaluate(() => document.body.innerText)).includes('x1'), 'the password is not in the page');
  await page.keyboard.press('Tab');
  await focused('Notes');
  await page.keyboard.press('Control+Tab');
  await press('checkbox', 'Subscribe');
  await said('subscribe=True');
  await focused('Subscribe', 'checkbox');
  await page.keyboard.press('Space');
  await said('subscribe=False');
  check((await ax('checkbox', 'Subscribe'))?.focused === true, 'the check box has the focus of the page');

  // What an assistive technology does.
  await press('radio', 'Large');
  await said('large=True');
  await page.getByRole('combobox', { name: 'Color' }).evaluate((el) => el.focus());
  await focused('Color', 'combobox');
  await page.keyboard.press('ArrowDown');
  await said('color=Green');
  await until(async () => (await ax('combobox', 'Color'))?.value === 'Green', 'the value of the combo box');
  await page.getByRole('slider', { name: 'Volume' }).evaluate((el) => el.focus());
  await focused('Volume', 'slider');
  await page.keyboard.press('ArrowRight');
  await said('volume=41');
  await press('option', 'Fruit 2');
  await said('fruit=Fruit 2');
  await until(async () => (await ax('option', 'Fruit 2'))?.selected === true, 'the item is selected');
  await focused('Fruit 2', 'option');
  await press('treeitem', 'Documents');
  await page.keyboard.press('ArrowRight');
  await said('expanded=Documents');
  await until(async () => (await ax('treeitem', 'Letters'))?.level === 2, 'the item inside has level 2');
  await press('tab', 'Details');
  await said('tab=Details');
  await until(async () => await page.getByText('The details page').count() === 1 && await page.getByText('The general page').count() === 0, 'the page of the tab');
  await press('link', 'More information');
  await said('link');

  // A menu: the selected item has the focus.
  await press('menuitem', 'File');
  await until(async () => await page.getByRole('menu').count() === 1, 'the menu is open');
  await focused('File', 'menuitem');
  await page.keyboard.press('ArrowDown');
  await focused('New', 'menuitem');
  await page.keyboard.press('ArrowDown');
  await focused('Read only', 'menuitemcheckbox');
  await page.keyboard.press('ArrowUp');
  await focused('New', 'menuitem');
  if (shots) {
    await shot(session, path.join(shots, `accessibility-${session.name}.png`));
  }

  await page.keyboard.press('Enter');
  await said('menu=new');
  await until(async () => await page.getByRole('menu').count() === 0, 'the menu is closed');

  // A notification is spoken.
  await press('button', 'Save');
  await until(() => page.evaluate(() => document.querySelector('[data-a11y-live=polite]').textContent === 'The document was saved'), 'the notification is spoken');
  await until(async () => await page.getByText('Saved', { exact: true }).count() === 1, 'the new text');

  // A modal message box: a dialog that hides the page behind it.
  await press('button', 'Open dialog');
  await said('dialog open');
  await until(async () => (await ax('dialog', 'Question'))?.modal === true, 'the message box is a modal dialog');
  await until(async () => !(await ax('button', 'Open dialog')), 'the page behind it is hidden');
  check(await page.getByText('Save the changes?').count() === 1, 'the text of the message box');
  await focused('Yes', 'button');
  await page.keyboard.press('ArrowRight');
  await focused('No', 'button');
  await press('button', 'Yes');
  await said('dialog=Yes');
  await focused('Open dialog', 'button');

  // The mouse works as before, on the canvas under the elements, which are where the controls are drawn.
  const box = await page.getByRole('checkbox', { name: 'Subscribe' }).boundingBox();
  await page.mouse.click(box.x + 8, box.y + box.height / 2);
  await until(async () => lines.filter((l) => l === 'WPFNT-A11Y subscribe=True').length === 2, 'a click of the mouse counts once');
  await page.waitForTimeout(300);
  check(lines.filter((l) => l.startsWith('WPFNT-A11Y subscribe=')).length === 3, 'and only once');

  await press('button', 'Turn off accessibility');
  await until(async () => await page.locator('[data-a11y-node]').count() === 0, 'turned off again');
  return failed;
}

(async () => {
  const [root, shots] = process.argv.slice(2);
  if (!root) {
    console.error('usage: node accessibility.js <published wwwroot> [screenshot folder]');
    process.exit(2);
  }

  const results = await Promise.all([{ name: 'jspi' }, { name: 'no-jspi', noJspi: true }].map(async (options) => {
    const session = await open(root, { ...options, query: 'a11ytest' });
    try {
      await wait(session, 'the test window', () => session.lines.includes('WPFNT-A11Y ready'));
      return await run(session, shots);
    } catch (error) {
      console.log(`FAIL ${session.name}: ${error.message}`);
      return 1;
    } finally {
      await close(session);
    }
  }));
  const failed = results.reduce((sum, n) => sum + n, 0);
  console.log(failed === 0 ? 'Accessibility test passed.' : `Accessibility test: ${failed} failed.`);
  process.exit(failed);
})().catch((error) => {
  console.error(error);
  process.exit(1);
});
