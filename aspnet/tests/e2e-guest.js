// Guest join in a real browser (Chromium on a phone screen): code + name → own page in under 30 s, no account;
// the browser closed and opened again; cookies cleared + personal link; offline. Usage:
//   node e2e-guest.js http://localhost:5080 <publicId> <joinCode>
const { chromium, devices } = require("playwright");
const fs = require("fs"), path = require("path");
const [base, publicId, code] = process.argv.slice(2);
const shots = path.join(__dirname, "e2e"); fs.mkdirSync(shots, { recursive: true });
const ok = (c, m) => { if (!c) { console.error("FAIL: " + m); process.exit(1); } console.log("ok  " + m); };

(async () => {
  const browser = await chromium.launch();
  const phone = { ...devices["Pixel 7"], locale: "ar-SA" };
  let ctx = await browser.newContext(phone);
  let page = await ctx.newPage();
  const errors = []; page.on("pageerror", e => errors.push(e.message));
  const name = "ضيف " + Math.random().toString(36).slice(2, 6);

  // 1. a new phone: the campaign link, the code and a name → own page, under 30 s, no account
  const t0 = Date.now();
  await page.goto(`${base}/t/${publicId}`);
  await page.fill("#g-code", code.toLowerCase());
  await page.fill("#g-name", name);
  await page.screenshot({ path: path.join(shots, "guest-join.png"), fullPage: false });
  await Promise.all([page.waitForURL(`${base}/g`), page.click("form[action$='/guest'] button")]);
  const secs = (Date.now() - t0) / 1000;
  ok(secs < 30, `joined in ${secs.toFixed(1)} s`);
  ok((await page.content()).includes(name), "own page shows the name");
  const cookie = (await ctx.cookies()).find(c => c.name === "riflo.guest");
  ok(cookie && cookie.httpOnly && cookie.sameSite === "Lax" && cookie.expires > Date.now() / 1000 + 86400, "key cookie: HttpOnly, Lax, lasts past the trip");
  const link = await page.inputValue("#my-link");
  ok(/\/g\/k\/[A-Za-z0-9_-]{43}$/.test(link), "personal link shown");
  await page.screenshot({ path: path.join(shots, "guest-page.png"), fullPage: true });

  // a free-time plan as a guest
  await page.goto(`${base}/g/plans/new`);
  await page.click("button[type=submit], form[action$='/plans/new'] button.btn-riflo, form[action$='/plans/new'] .btn-accent");
  await page.waitForURL(/\/g\/plans\/\d+$/);
  const planUrl = page.url();
  ok(true, "plan made as a guest: " + planUrl.replace(base, ""));

  // 7. offline: pages opened before still show
  await page.goto(`${base}/g`); await page.waitForTimeout(1500); // service worker installed and page kept
  await page.goto(`${base}/g`); await page.goto(planUrl); await page.waitForTimeout(800);
  await ctx.setOffline(true);
  await page.goto(`${base}/g`);
  ok((await page.content()).includes(name), "offline: own page still shows");
  ok(await page.isVisible(".offline-bar"), "offline bar visible");
  await page.goto(planUrl);
  ok((await page.locator("h1").count()) > 0 && !(await page.content()).includes("غير محفوظة"), "offline: the plan still shows");
  await page.screenshot({ path: path.join(shots, "guest-offline.png") });
  await ctx.setOffline(false);

  // 3. the browser closed and opened again (same saved cookies): straight in
  const state = await ctx.storageState(); await ctx.close();
  ctx = await browser.newContext({ ...phone, storageState: state }); page = await ctx.newPage();
  await page.goto(`${base}/g`);
  ok((await page.content()).includes(name), "reopened: still in, no code");

  // 4. cookies cleared: the personal link brings them back
  await ctx.clearCookies();
  await page.goto(`${base}/g`);
  ok((await page.content()).includes("لم يعد يعمل") || (await page.content()).includes("no longer"), "cookies cleared: not in");
  await page.goto(link);
  ok(page.url() === `${base}/g` && (await page.content()).includes(name), "personal link: back in the same place, key gone from the address");
  ok(errors.length === 0, "no script errors");
  await browser.close();
  console.log("ALL OK");
})().catch(e => { console.error(e); process.exit(1); });
