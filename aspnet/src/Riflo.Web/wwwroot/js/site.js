// RIFLO — small enhancements; every page also works without JavaScript.
(function () {
  "use strict";
  const $ = (s, r) => (r || document).querySelector(s);
  const $$ = (s, r) => Array.from((r || document).querySelectorAll(s));

  // Selects that save on change (language, bus assignment).
  $$(".js-autosubmit").forEach(el => el.addEventListener("change", () => el.form && el.form.requestSubmit()));

  // Confirm before destructive actions.
  $$("form.js-confirm").forEach(f => f.addEventListener("submit", e => { if (!window.confirm(f.dataset.confirm || "?")) e.preventDefault(); }));

  $$(".js-print").forEach(b => b.addEventListener("click", () => window.print()));

  $$(".js-copy").forEach(b => b.addEventListener("click", async () => {
    const input = $(b.dataset.target);
    if (!input) return;
    try { await navigator.clipboard.writeText(input.value); } catch { input.select(); document.execCommand("copy"); }
    const old = b.textContent; b.textContent = b.dataset.done || "✓"; setTimeout(() => (b.textContent = old), 1500);
  }));

  function debounce(fn, ms) { let t; return (...a) => { clearTimeout(t); t = setTimeout(() => fn(...a), ms); }; }

  // Registration: person or campaign, live user-name and licence checks.
  const reg = $(".js-register");
  if (reg) {
    const agencyBox = $(".js-agency-fields", reg);
    const sync = () => { const v = $("input[name=Kind]:checked", reg)?.value; agencyBox.hidden = v !== "Agency"; };
    $$(".js-kind", reg).forEach(r => r.addEventListener("change", sync)); sync();

    const u = $(".js-username", reg), us = $("#username-status");
    if (u && us) {
      const check = debounce(async () => {
        const v = u.value.trim(); if (!v) return;
        us.textContent = us.dataset.checking;
        try {
          const r = await fetch("/api/accounts/username-available?userName=" + encodeURIComponent(v), { headers: { Accept: "application/json" } });
          const j = await r.json();
          us.textContent = j.available ? us.dataset.available : (us.dataset[j.reason] || us.dataset.taken);
          us.className = "form-text " + (j.available ? "text-success" : "text-danger");
        } catch { us.textContent = ""; }
      }, 400);
      u.addEventListener("input", check);
    }
    const l = $(".js-license", reg), ls = $("#license-status");
    if (l && ls) {
      const check = debounce(async () => {
        const v = l.value.trim(); if (v.length < 3) return;
        ls.textContent = ls.dataset.checking;
        try {
          const r = await fetch("/api/licenses/check?number=" + encodeURIComponent(v), { headers: { Accept: "application/json" } });
          const j = await r.json();
          if (j.alreadyRegistered) { ls.textContent = ls.dataset.used; ls.className = "form-text text-danger"; }
          else if (j.found) { ls.textContent = ls.dataset.found + " " + (j.companyNameAr || ""); ls.className = "form-text text-success"; }
          else { ls.textContent = ls.dataset.notfound; ls.className = "form-text warn-text"; }
        } catch { ls.textContent = ""; }
      }, 500);
      l.addEventListener("input", check);
    }
  }

  // Map pickers (Leaflet, OpenStreetMap tiles): click or drag to set the point.
  const pickers = [];
  if (window.L) {
    $$(".map-picker").forEach(el => {
      const lat = $(el.dataset.lat), lng = $(el.dataset.lng);
      const start = [parseFloat(lat.value) || 24.4672, parseFloat(lng.value) || 39.6112];
      const map = L.map(el).setView(start, 14);
      L.tileLayer("https://tile.openstreetmap.org/{z}/{x}/{y}.png", { maxZoom: 19, attribution: "© OpenStreetMap" }).addTo(map);
      let marker = null;
      const place = (ll, pan) => {
        if (!marker) { marker = L.marker(ll, { draggable: true }).addTo(map); marker.on("dragend", () => set(marker.getLatLng())); }
        marker.setLatLng(ll); if (pan) map.setView(ll, Math.max(map.getZoom(), 15));
      };
      const set = ll => { lat.value = ll.lat.toFixed(6); lng.value = ll.lng.toFixed(6); };
      if (el.dataset.empty !== "true" || lat.value) place(start, false);
      map.on("click", e => { place(e.latlng, false); set(e.latlng); });
      const fromInputs = () => { const a = parseFloat(lat.value), b = parseFloat(lng.value); if (!isNaN(a) && !isNaN(b)) place([a, b], true); };
      lat.addEventListener("change", fromInputs); lng.addEventListener("change", fromInputs);
      pickers.push({ el, place, set, map });
      // Maps inside <details> need a size refresh when opened.
      const d = el.closest("details"); if (d) d.addEventListener("toggle", () => d.open && map.invalidateSize());
    });
  }

  // A pasted Google Maps link fills the point (the server reads it again on save).
  function parseLink(s) {
    try { s = decodeURIComponent(s.trim()); } catch { s = s.trim(); }
    const n = "(-?\\d{1,3}(?:\\.\\d+)?)";
    for (const p of ["!3d" + n + "!4d" + n, "@" + n + "," + n, "[?&](?:q|query|ll|destination|center)=" + n + ",\\s*" + n, "^" + n + "\\s*,\\s*" + n + "$"]) {
      const m = s.match(new RegExp(p)); if (m) return { lat: parseFloat(m[1]), lng: parseFloat(m[2]) };
    }
    return null;
  }
  $$(".js-maplink").forEach(inp => inp.addEventListener("input", () => {
    const p = parseLink(inp.value); if (!p) return;
    const lat = $(inp.dataset.lat), lng = $(inp.dataset.lng);
    lat.value = p.lat.toFixed(6); lng.value = p.lng.toFixed(6);
    const pk = pickers.find(x => x.el.dataset.lat === inp.dataset.lat); if (pk) pk.place([p.lat, p.lng], true);
  }));
})();
