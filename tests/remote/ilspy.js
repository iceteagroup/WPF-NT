// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.
//
// ILSpy (github.com/icsharpcode/ILSpy), the official Windows release (net10.0-windows, WPF), unmodified: served by
// wpf-nt serve on the WPF NT desktop runtime with the Windows Forms add-on, as deploy/Dockerfile serves it, run by
// tests/remote/run.sh. Used in Chromium like a person would, and checked from the inside through its MCP:
//
// - its main window is the page, with its default assembly list (the framework's assemblies);
// - a click on an assembly in the page selects it (its summary is decompiled), the Right key expands it;
// - its search (Ctrl+Shift+F and typing in the page) finds StringBuilder's members, and a double click on a
//   result shows the decompiled C# in the editor;
// - File > Open (Ctrl+O in the page) opens WPF NT's file dialog; a double click on a file there loads that assembly
//   into the tree and shows its decompiled assembly attributes.
//
//   node ilspy.js <url> <results dir> <MCP name> <folder of ILSpy> <wpf-nt command...>

const { chromium } = require('playwright');
const { check, finish, until, mcpOf, shows, ended } = require('./common');

const [url, results, name, folder, ...runner] = process.argv.slice(2);
const mcp = mcpOf(runner, name);

/** The matches of a selector (texts of the visual tree included). */
const find = (selector) => mcp('find', selector, '--all')?.matches ?? [];
const centre = (b) => ({ x: b.x + (b.width / 2), y: b.y + (b.height / 2) });
/** The items of the assembly tree (ILSpy's SharpTreeView). */
const treeItems = () => find('type:SharpTreeViewItem');
/** The text of ILSpy's decompiler view (its AvalonEdit TextEditor, named textEditor). */
const editorText = () => mcp.text('textEditor') ?? '';

(async () => {
  const browser = await chromium.launch();
  try {
    const page = await browser.newPage({ viewport: { width: 1280, height: 800 }, deviceScaleFactor: 1 });
    page.on('dialog', (dialog) => dialog.accept());
    page.on('pageerror', (e) => check(false, `page error: ${e.message}`));
    await page.goto(url);
    check(await until(() => shows(page), 60000), 'the page shows ILSpy');
    check(await until(() => mcp('info')?.platform === 'Remote', 30000), 'it runs on the server with the remote platform (MCP answers)');
    // An assembly's item: its text (for MCP) is the assembly's file.
    const corelib = () => treeItems().find((m) => m.text?.endsWith('/System.Private.CoreLib.dll'));
    if (!check(await until(() => !!corelib(), 30000), 'its default assembly list is in the tree (System.Private.CoreLib)')) {
      console.log(`  (the tree: ${treeItems().map((m) => m.text).join(', ')})`);
    }
    check(!(await ended(page)), 'it did not end (the Windows Forms add-on is there)');
    await page.waitForTimeout(1500);
    await page.screenshot({ path: `${results}/ilspy.png` });

    // A click on System.Private.CoreLib in the page selects it (its summary in the editor); the Right key expands it.
    // ILSpy's own behaviour: with no node to restore (a new profile), the first click into the inactive Assemblies pane
    // only activates it (AssemblyListPane focuses itself when its pane becomes active, which takes the focus from the
    // item before it is selected), as on Windows; the next click selects.
    const assembly = corelib()?.bounds;
    if (assembly) {
      const at = { x: assembly.x + 80, y: assembly.y + (assembly.height / 2) };
      await page.mouse.click(at.x, at.y);
      if (!(await until(() => /System\.Private\.CoreLib, Version=/.test(editorText()), 3000))) {
        await page.mouse.click(at.x, at.y);
      }
      check(await until(() => /System\.Private\.CoreLib, Version=/.test(editorText()), 30000), 'a click on the assembly selects it and decompiles its summary');
      await page.keyboard.press('ArrowRight');
      check(await until(() => treeItems().some((m) => m.text === 'System.Collections.Generic'), 20000), 'the Right key expands it (its namespaces are listed)');
      await page.waitForTimeout(1000);
      await page.screenshot({ path: `${results}/ilspy-tree.png` });
    } else {
      check(false, 'the System.Private.CoreLib item of the tree is found');
    }

    // Search: Ctrl+Shift+F in the page opens the search pane with the focus in its box; typing searches.
    await page.keyboard.press('Control+Shift+F');
    await page.waitForTimeout(1500);
    await page.keyboard.type('StringBuilder', { delay: 20 });
    check(await until(() => find('StringBuilder.StringBuilder()').length > 0, 30000), 'typing in the page searches (StringBuilder\'s constructors are found)');
    const result = find('StringBuilder.StringBuilder()')[0]?.bounds;
    if (result) {
      await page.mouse.dblclick(centre(result).x, centre(result).y);
      check(await until(() => /public StringBuilder\(\)/.test(editorText()), 30000), 'a double click on a result shows its decompiled C# in the editor');
      await page.waitForTimeout(1000);
      await page.screenshot({ path: `${results}/ilspy-decompiled.png` });
    } else {
      check(false, 'the search result is found');
    }

    // File > Open: WPF NT's file dialog; a double click on ICSharpCode.Decompiler.dll there loads it.
    await page.keyboard.press('Control+o');
    check(await until(() => mcp('windows')?.windows?.some((w) => w.modal || w.kind === 'dialog'), 20000), 'Ctrl+O in the page opens the file dialog');
    await page.waitForTimeout(1000);
    const file = find('ICSharpCode.Decompiler.dll').find((m) => m.bounds)?.bounds;
    if (file) {
      await page.mouse.dblclick(centre(file).x, centre(file).y);
      check(await until(() => !mcp('windows')?.windows?.some((w) => w.modal || w.kind === 'dialog'), 10000), 'a double click on a file closes the dialog');
      check(await until(() => /AssemblyTitle\("ICSharpCode\.Decompiler"\)/.test(editorText()), 30000), 'the assembly is loaded and its attributes decompiled');
      await page.waitForTimeout(1000);
      await page.screenshot({ path: `${results}/ilspy-opened.png` });
    } else {
      check(false, `the dialog lists ILSpy's folder (${folder})`);
    }
  } catch (e) {
    check(false, `${e.stack || e}`);
  } finally {
    await browser.close();
  }

  finish('ilspy');
})();
