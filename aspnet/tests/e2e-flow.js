const { chromium } = require('playwright');
const fs = require('fs');
const B = 'http://localhost:5080';
const S = __dirname;
const adminPass = process.env.RIFLO_ADMIN_PASSWORD;
const run = Date.now().toString(36).slice(-5);
const shots = S + '/e2e/shots/';
const log = (...a) => console.log(...a);
function must(cond, msg) { if (!cond) throw new Error('FAILED: ' + msg); log('ok -', msg); }

(async () => {
  const browser = await chromium.launch();
  const errors = [];
  const ctx = async (lang) => {
    const c = await browser.newContext({ viewport: { width: 1280, height: 900 } });
    await c.addCookies([{ name: 'lang', value: lang, url: B }]);
    const p = await c.newPage();
    p.on('console', m => { if (m.type() === 'error') errors.push(m.text()); });
    p.on('pageerror', e => errors.push(e.message));
    return p;
  };
  const login = async (p, u, pw) => { await p.goto(B + '/account/login'); await p.fill('#UserName', u); await p.fill('#Password', pw); await Promise.all([p.waitForNavigation(), p.click('form[action="/account/login"] button.btn-riflo')]); };

  // 1) Admin adds a licensed company to the registry.
  const admin = await ctx('ar');
  await login(admin, 'riflo.admin', adminPass);
  must(admin.url().endsWith('/admin'), 'admin lands on admin dashboard');
  const lic = '77' + String(Date.now()).slice(-8);
  await admin.goto(B + '/admin/licenses');
  await admin.fill('#ln', lic); await admin.fill('#na', 'النور للعمرة'); await admin.fill('#ne', 'Al Noor Umrah');
  await Promise.all([admin.waitForNavigation(), admin.click('form[action="/admin/licenses"] button')]);
  must((await admin.content()).includes(lic), 'licence added to registry');

  // 2) Agency registers with that licence → verified at once; live checks work.
  const ag = await ctx('ar');
  await ag.goto(B + '/account/register?kind=Agency');
  await ag.check('#kind-agency');
  await ag.fill('#UserName', 'riflo.admin');
  await ag.waitForFunction(() => document.querySelector('#username-status').classList.contains('bad'));
  must(true, 'live check: taken user name flagged');
  await ag.fill('#UserName', 'alnoor' + run);
  await ag.waitForFunction(() => document.querySelector('#username-status').classList.contains('good'));
  must(true, 'live check: free user name accepted');
  await ag.fill('#DisplayName', 'مكتب النور');
  // Password rules tick live; a confirmation that does not match turns red; the "still needed" list counts down.
  await ag.fill('#Password', 'noor');
  must(await ag.locator('#Password-rules li[data-rule=len].bad').count() === 1 && await ag.locator('#Password-rules li[data-rule=letter].ok').count() === 1, 'password rules: too short flagged, letter ticked');
  await ag.fill('#Password', 'Noor12345');
  must(await ag.locator('#Password-rules li.ok').count() === 3, 'password rules all met');
  await ag.fill('#ConfirmPassword', 'Noor1234');
  must(await ag.locator('#ConfirmPassword.is-invalid').count() === 1 && await ag.locator('#ConfirmPassword-msg.bad').count() === 1, 'confirmation that does not match is red while typing');
  await ag.screenshot({ path: shots + 'register-mismatch-ar.png', fullPage: true });
  const before = await ag.locator('.js-todo-count').textContent();
  // Submitting now is stopped on the client and points at what is missing.
  await ag.click('form.js-register > button');
  must(ag.url().includes('/account/register'), 'incomplete form is not sent');
  await ag.fill('#ConfirmPassword', 'Noor12345');
  must(await ag.locator('#ConfirmPassword.is-valid').count() === 1 && await ag.locator('.js-todo li[data-todo=match].ok').count() === 1, 'matching confirmation turns green and is ticked off (' + before + ' left before)');
  await ag.fill('#AgencyNameAr', 'النور للعمرة'); await ag.fill('#AgencyNameEn', 'Al Noor Umrah');
  await ag.fill('#LicenseNumber', lic);
  await ag.waitForFunction(() => document.querySelector('#license-status').classList.contains('good'));
  must(true, 'live licence check finds the registry entry');
  await ag.fill('#CrNumber', '4030000000');
  await ag.check('#AcceptTerms');
  must(await ag.locator('.todo.done').count() === 1, 'everything needed is done: the list turns green');
  await ag.screenshot({ path: shots + 'register-agency-ar.png', fullPage: true });
  await Promise.all([ag.waitForNavigation(), ag.click('form.js-register button[type=submit], form.js-register > button')]);
  must(ag.url().endsWith('/agency'), 'agency lands on its dashboard');
  must((await ag.content()).includes('موثّق'), 'agency licence verified automatically');

  // Settings: guide + booking WhatsApp.
  await ag.goto(B + '/agency/settings');
  await ag.fill('#GuideWhatsApp', '0551234567'); await ag.fill('#BookingWhatsApp', '+966 55 765 4321');
  await Promise.all([ag.waitForNavigation(), ag.click('form[action="/agency/settings"] button')]);

  // 3) A trip needs a code from the admin. The admin makes one; it is shown once.
  await admin.goto(B + '/admin/trip-codes');
  await admin.fill('#note', 'النور ' + run);
  await Promise.all([admin.waitForNavigation(), admin.click('form[action="/admin/trip-codes"] button')]);
  const tripCode = (await admin.locator('.new-code code').first().textContent()).trim();
  must(/^RT-[2-9A-HJ-NP-Z]{4}-[2-9A-HJ-NP-Z]{4}$/.test(tripCode), 'admin made a trip code: ' + tripCode.slice(0, 3) + '…');
  await admin.screenshot({ path: shots + 'admin-trip-codes-ar.png', fullPage: true });
  await admin.reload();
  must(!(await admin.content()).includes(tripCode), 'the code is shown only once');

  // Without a valid code the trip is not created.
  await ag.goto(B + '/agency/trips/new');
  const fillTrip = async () => {
    await ag.fill('#Title', 'عمرة رجب – الفوج الأول');
    await ag.fill('#StartDate', '2027-01-05'); await ag.fill('#EndDate', '2027-01-07');
    await ag.fill('#HotelName', 'فندق الأنصار');
    await ag.fill('#HotelLink', 'https://www.google.com/maps/place/x/@24.4689,39.6105,17z');
  };
  await fillTrip();
  await ag.fill('#CreationCode', 'rt22223333');
  must(await ag.inputValue('#CreationCode') === 'RT-2222-3333', 'code field formats as you type');
  await Promise.all([ag.waitForNavigation(), ag.click('form[action="/agency/trips/save"] button.btn-riflo')]);
  must((await ag.content()).includes('alert-danger') && ag.url().endsWith('/agency/trips/save'), 'a made-up code is refused');
  await ag.screenshot({ path: shots + 'agency-trip-code-refused-ar.png', fullPage: true });

  // With the admin's code it works.
  await ag.goto(B + '/agency/trips/new');
  await fillTrip();
  await ag.fill('#CreationCode', tripCode.toLowerCase());
  must((await ag.inputValue('#HotelLat')).startsWith('24.4689'), 'Google Maps link fills the hotel point');
  await Promise.all([ag.waitForNavigation(), ag.click('form[action="/agency/trips/save"] button.btn-riflo')]);
  const tripUrl = ag.url().split('?')[0];
  must(/\/agency\/trips\/\d+$/.test(tripUrl), 'trip created with the admin code');
  await admin.goto(B + '/admin/trip-codes');
  must((await admin.content()).includes('عمرة رجب'), 'admin sees which trip used the code');
  const tripId = tripUrl.split('/').pop();

  // Programme: bus on day 2, 08:00–12:00, Quba + Uhud martyrs, plus a custom place.
  await ag.goto(tripUrl + '?tab=programme');
  const f = ag.locator('form[action$="/events"]').last();
  await f.locator('select[name=EventDate]').selectOption('2027-01-06');
  await f.locator('input[name=Start]').fill('08:00'); await f.locator('input[name=End]').fill('12:00');
  await f.locator('input[name=Note]').fill('جولة المزارات');
  await f.locator('select[name=PlaceIds]').selectOption(['quba', 'uhud']);
  await f.locator('input[name=CustomName]').fill('مزرعة تمور الحملة');
  await f.locator('input[name=CustomLat]').fill('24.4400'); await f.locator('input[name=CustomLng]').fill('39.6200');
  await Promise.all([ag.waitForNavigation(), f.locator('button').click()]);
  if (!(await ag.content()).includes("مزرعة تمور الحملة")) { console.log(ag.url()); console.log(await ag.locator(".alert").allTextContents()); }
  must((await ag.content()).includes('مزرعة تمور الحملة'), 'event with catalogue + custom place saved');

  // Buses: two buses, 2 and 40 seats.
  for (const [n, c] of [['باص ١', '1'], ['باص ٢', '40']]) {
    await ag.goto(tripUrl + '?tab=buses');
    const bf = ag.locator('form[action$="/buses"]').last();
    await bf.locator('input[name=Name]').fill(n); await bf.locator('input[name=Capacity]').fill(c);
    await Promise.all([ag.waitForNavigation(), bf.locator('button').click()]);
  }
  must((await ag.content()).includes('باص ٢'), 'buses added');

  // 4) Admin creates the join code (suggested from the name) with a welcome message.
  await admin.goto(B + '/admin/codes');
  const codeInput = admin.locator(`#code-${tripId}`);
  const suggested = await codeInput.inputValue();
  must(/^ALNOOR-27/.test(suggested), 'code suggested from the organization name: ' + suggested);
  await admin.fill(`#welcome-${tripId}`, 'أهلًا بكم مع النور للعمرة! تقبّل الله منا ومنكم.');
  await Promise.all([admin.waitForNavigation(), admin.locator(`form[action="/admin/codes/${tripId}"]`).first().locator('button').click()]);
  must((await admin.content()).includes(suggested), 'join code saved');
  await admin.screenshot({ path: shots + 'admin-codes-ar.png', fullPage: true });

  // Public page.
  await ag.goto(tripUrl);
  const publicUrl = await ag.inputValue('#public-url');
  await ag.screenshot({ path: shots + 'agency-trip-overview-ar.png', fullPage: true });
  const pub = await ctx('en');
  await pub.goto(publicUrl);
  must((await pub.content()).includes('Join this campaign'), 'public campaign page (en) with booking button');
  await pub.screenshot({ path: shots + 'campaign-public-en.png', fullPage: true });
  // Booking: a short request is kept for the campaign, then the page opens the campaign's WhatsApp by itself.
  let waUrl = '';
  await pub.route('https://wa.me/**', r => { waUrl = r.request().url(); r.fulfill({ status: 200, contentType: 'text/html', body: '<p>wa</p>' }); });
  await Promise.all([pub.waitForNavigation(), pub.click('a[href$="/book"]')]);
  await pub.fill('#Name', 'Yusuf'); await pub.fill('#People', '4'); await pub.fill('#Phone', '0551112233');
  await pub.screenshot({ path: shots + 'booking-form-en.png', fullPage: true });
  await Promise.all([pub.waitForNavigation(), pub.click('form[action$="/book"] button')]);
  must((await pub.content()).includes('Your request number'), 'booking request saved, number shown');
  await pub.screenshot({ path: shots + 'booking-sent-en.png', fullPage: true });
  await pub.waitForURL(/wa\.me/, { timeout: 5000 });
  must(waUrl.includes('wa.me/966557654321') && decodeURIComponent(waUrl).includes('Yusuf'), 'then opens the campaign WhatsApp with the request in the message');

  // 5) Pilgrims register (Urdu, Indonesian), join with the code.
  const pilgrims = [];
  for (const [lang, name] of [['ur', 'عبداللہ'], ['id', 'Siti'], ['en', 'Omar']]) {
    const p = await ctx(lang);
    await p.goto(publicUrl);
    // the campaign page offers joining as a guest (code + name) and signing in; this pilgrim wants an account
    must(await p.isVisible('#g-code') && await p.isVisible('#g-name'), `${lang}: campaign page offers joining with the code and a name`);
    await p.goto(`${B}/account/register?kind=Pilgrim&returnUrl=${encodeURIComponent(new URL(publicUrl).pathname)}`);
    const u = `${lang}p${run}`;
    await p.fill('#UserName', u); await p.fill('#DisplayName', name); await p.fill('#Password', 'Pilgrim123'); await p.fill('#ConfirmPassword', 'Pilgrim123');
    await p.check('#AcceptTerms');
    await Promise.all([p.waitForNavigation(), p.click('form.js-register > button')]);
    must(p.url().includes('/t/'), `${lang}: back on the campaign page after sign-up`);
    await p.fill('#code', suggested.toLowerCase());
    await Promise.all([p.waitForNavigation(), p.click(`form[action$="/join"] button`)]);
    must(p.url().endsWith('/me') && (await p.content()).includes('تقبّل الله'), `${lang}: joined with a lower-case code and sees the welcome message`);
    pilgrims.push([lang, p]);
  }
  const [, ur] = pilgrims[0];
  await ur.screenshot({ path: shots + 'pilgrim-dashboard-ur.png', fullPage: true });

  // Wrong code is refused.
  await ur.goto(B + '/me'); await ur.fill('#join-code', 'WRONG-00');
  await Promise.all([ur.waitForNavigation(), ur.click('form[action="/me/join"] button')]);
  must((await ur.content()).includes('alert-danger'), 'wrong join code refused');

  // 6) Plan with the campaign.
  const [, idp] = pilgrims[1];
  await idp.goto(B + '/me');
  await Promise.all([idp.waitForNavigation(), idp.click('a[href^="/me/plans/new?trip="]')]);
  await idp.selectOption('#RestAfterDhuhr', '60');
  await Promise.all([idp.waitForNavigation(), idp.click('form[action="/me/plans/new"] button.btn-lg')]);
  must(/\/me\/plans\/\d+$/.test(idp.url()), 'plan generated');
  const html = await idp.content();
  must(html.includes('Bersama rombongan') && html.includes('Hari 2'), 'plan (id) shows the group event on day 2');
  must(!/>Masjid Quba</.test(html.split('Tempat yang tidak masuk rencana')[0].replace(/Bersama rombongan[\s\S]*?<\/li>/g, '')), 'Quba (programme place) not scheduled as own visit');
  await idp.screenshot({ path: shots + 'plan-id.png', fullPage: true });
  // Day 2: every own visit starts after 13:00 (12:00 return + 60 min rest).
  const day2 = idp.locator('section.day-card').nth(1);
  const times = await day2.locator('li.tl-visit .tl-time').allTextContents();
  must(times.every(t => t >= '13:00'), 'day 2 visits only after the bus + rest: ' + times.join(','));
  must(times.length <= 2, 'day 2 has at most 2 visits');

  // 7) Agency: riders, auto-seat (bus 1 has 1 seat), counts.
  await ag.goto(tripUrl + '?tab=riders');
  must((await ag.locator('tbody tr').count()) === 3, 'agency sees the 3 joined pilgrims');
  await Promise.all([ag.waitForNavigation(), ag.click('form[action$="/auto-assign"] button')]);
  must((await ag.content()).includes('alert-success'), 'auto-seating seats everyone');
  await ag.screenshot({ path: shots + 'agency-riders-ar.png', fullPage: true });
  await ag.goto(B + '/agency');
  await ag.screenshot({ path: shots + 'agency-dashboard-ar.png', fullPage: true });
  const stat = await ag.locator('.stat__value').allTextContents();
  must(stat[1] === '3' && stat[2] === '2' && stat[3] === '41' && stat[4] === '3' && stat[5] === '0', 'dashboard counts: members 3, buses 2, seats 41, riders 3, unassigned 0 → ' + stat.join('/'));
  // Pilgrim sees the bus.
  await ur.goto(B + '/me');
  must((await ur.content()).includes('باص'), 'pilgrim sees their bus');

  // 7b) Field work: the booking request, a notice, rooms, boarding.
  await ag.goto(tripUrl + '?tab=requests');
  must((await ag.content()).includes('Yusuf'), 'agency sees the booking request');
  await Promise.all([ag.waitForNavigation(), ag.selectOption('select[name="status"]', 'Contacted')]);
  must((await ag.locator('select[name="status"]').inputValue()) === 'Contacted', 'request marked contacted');
  await ag.screenshot({ path: shots + 'agency-requests-ar.png', fullPage: true });
  await ag.goto(tripUrl + '?tab=notices');
  await ag.click('label[for="nk-meeting"]');
  await ag.fill('#n-text', 'التجمع عند البوابة ٢٥ الساعة ٨:٣٠ بدل البوابة ٢١');
  await Promise.all([ag.waitForNavigation(), ag.click('form[action$="/notices"] button')]);
  must((await ag.content()).includes('البوابة ٢٥'), 'notice sent');
  await ag.screenshot({ path: shots + 'agency-notices-ar.png', fullPage: true });
  await ag.goto(tripUrl + '?tab=riders');
  for (let i = 0; i < 2; i++) {
    await ag.goto(tripUrl + '?tab=riders');
    await ag.locator('form.room-form input[name="room"]').nth(i).fill(String(1201 + i));
    await Promise.all([ag.waitForNavigation(), ag.locator('form.room-form button').nth(i).click()]);
  }
  await ag.goto(tripUrl + '?tab=boarding');
  must((await ag.locator('.board-list li').count()) === 3, 'boarding list has the 3 riders');
  await Promise.all([ag.waitForNavigation(), ag.locator('.board-list li:not(.is-on) .btn-board').first().click()]);
  await Promise.all([ag.waitForNavigation(), ag.locator('.board-list li:not(.is-on) .btn-board').first().click()]);
  must((await ag.locator('.board-list li.is-on').count()) === 2, 'two riders ticked on the bus');
  await ag.screenshot({ path: shots + 'agency-boarding-ar.png', fullPage: true });
  for (const [, p] of pilgrims) { await p.goto(B + '/me'); }
  const seen = await Promise.all(pilgrims.map(async ([, p]) => (await p.content()).includes('البوابة ٢٥')));
  must(seen.every(x => x), 'every rider sees the notice on their page');
  const roomsSeen = await Promise.all(pilgrims.map(async ([, p]) => /120[12]/.test(await p.content())));
  must(roomsSeen.filter(x => x).length === 2, 'two riders see their room');
  must((await ur.locator('a.btn-whatsapp[href^="https://wa.me/"]').count()) > 0, 'pilgrim has a WhatsApp button to the campaign');
  await ur.screenshot({ path: shots + 'pilgrim-v2-ur.png', fullPage: true });

  // 7c) A guest: the code and a name on the campaign page, no account. The campaign sees them and can send their link.
  const gp = await ctx('ar');
  await gp.goto(publicUrl);
  await gp.fill('#g-code', suggested.toLowerCase()); await gp.fill('#g-name', 'أبو سالم');
  await Promise.all([gp.waitForNavigation(), gp.click('form[action$="/guest"] button')]);
  must(gp.url() === B + '/g' && (await gp.content()).includes('أبو سالم'), 'guest: joined with the code and a name, no account');
  must((await gp.content()).includes('البوابة ٢٥'), 'guest sees the campaign notice');
  await ag.goto(tripUrl + '?tab=riders');
  must((await ag.locator('tbody tr').count()) === 4 && (await ag.content()).includes('أبو سالم'), 'agency sees the guest among the riders');
  await ag.screenshot({ path: shots + 'agency-riders-guest-ar.png', fullPage: true });
  await ag.route('https://wa.me/**', r => r.fulfill({ status: 200, body: 'wa' }));
  await Promise.all([ag.waitForNavigation(), ag.click('form[action$="/guest-link"]:not(.js-confirm) button')]);
  must(decodeURIComponent(await ag.locator('a.js-go').getAttribute('href')).includes('/g/k/'), 'send their link: WhatsApp with the personal link');
  await ag.goto(tripUrl + '?tab=riders');

  // 8) Second agency with an unknown licence is pending; cannot see the other agency's trip.
  const ag2 = await ctx('en');
  await ag2.goto(B + '/account/register?kind=Agency');
  await ag2.check('#kind-agency');
  await ag2.fill('#UserName', 'other' + run); await ag2.fill('#DisplayName', 'Other'); await ag2.fill('#Password', 'Other12345'); await ag2.fill('#ConfirmPassword', 'Other12345');
  await ag2.fill('#AgencyNameAr', 'حملة أخرى'); await ag2.fill('#LicenseNumber', '99' + String(Date.now()).slice(-8)); await ag2.check('#AcceptTerms');
  await Promise.all([ag2.waitForNavigation(), ag2.click('form.js-register > button')]);
  must((await ag2.content()).includes('Pending'), 'unknown licence → pending');
  const r = await ag2.goto(tripUrl);
  must(r.status() === 404, 'another agency cannot open this trip (404)');
  const r2 = await ag2.goto(B + '/admin');
  must(ag2.url().includes('/account/denied'), 'agency cannot open admin pages');
  await admin.goto(B + '/admin/agencies?status=Pending');
  await admin.screenshot({ path: shots + 'admin-agencies-ar.png', fullPage: true });
  await admin.goto(B + '/admin');
  await admin.screenshot({ path: shots + 'admin-dashboard-ar.png', fullPage: true });

  // Phone width: the panel's sidebar opens from the menu button.
  await ag.setViewportSize({ width: 390, height: 844 });
  await ag.goto(B + '/agency');
  must(!(await ag.locator('#sidebar').isVisible()) || (await ag.locator('#sidebar').boundingBox()).x >= 390 || (await ag.locator('#sidebar').boundingBox()).x + 232 <= 0, 'phone: sidebar hidden');
  await ag.screenshot({ path: shots + 'agency-phone-ar.png', fullPage: true });
  await ag.click('.js-nav-toggle');
  await ag.waitForTimeout(300);
  const sb = await ag.locator('#sidebar').boundingBox();
  must(sb && sb.x >= 0 && sb.x + sb.width <= 391, 'phone: menu button opens the sidebar');
  await ag.screenshot({ path: shots + 'agency-phone-menu-ar.png' });
  await ag.setViewportSize({ width: 1280, height: 900 });

  // Phone width, Urdu RTL.
  await ur.setViewportSize({ width: 390, height: 844 });
  await ur.goto(B + '/me'); await ur.screenshot({ path: shots + 'pilgrim-phone-ur.png', fullPage: true });
  must((await ur.getAttribute('html', 'dir')) === 'rtl', 'Urdu is right-to-left');

  must(errors.filter(e => !/status of 404/.test(e)).length === 0, 'no browser console errors: ' + errors.join(' | '));
  await browser.close();
  log('ALL OK');
})().catch(e => { console.error(e.message); process.exit(1); });
