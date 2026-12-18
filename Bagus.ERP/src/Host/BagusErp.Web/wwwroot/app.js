(() => {
  // Validated for colour-blind separation on both surfaces; the order is fixed.
  const palettes = { light: ["#2B59C3", "#C9772B", "#008F86", "#8A4FBF", "#C2416B", "#6B8E23"], dark: ["#5B86E8", "#C9772B", "#1E9A94", "#9466D6", "#DB5C7E", "#7A9C2E"] };
  const ink = { light: { text: "#16203A", soft: "#55617D", line: "#E3E8F2", card: "#FFFFFF" }, dark: { text: "#E6EBF7", soft: "#9DA9C4", line: "#27324A", card: "#141C2E" } };
  const still = matchMedia("(prefers-reduced-motion: reduce)").matches;
  const full = v => Number(v).toLocaleString(document.documentElement.lang);
  const short = v => { const id = document.documentElement.lang === "id", a = Math.abs(v); return a >= 1e9 ? (v / 1e9).toLocaleString(undefined, { maximumFractionDigits: 1 }) + (id ? " M" : "B") : a >= 1e6 ? (v / 1e6).toLocaleString(undefined, { maximumFractionDigits: 1 }) + (id ? " jt" : "M") : a >= 1e4 ? (v / 1e3).toLocaleString(undefined, { maximumFractionDigits: 0 }) + (id ? " rb" : "K") : full(v); };
  const clip = (s, n) => s.length > n ? s.slice(0, n - 1) + "…" : s;
  const charts = new Map(), resize = new ResizeObserver(list => list.forEach(e => charts.get(e.target)?.chart.resize()));
  let scene;

  function option(m, dark) {
    const c = ink[dark ? "dark" : "light"], colors = palettes[dark ? "dark" : "light"], many = m.series.length > 1, base = { color: colors, animation: !still, animationDuration: 350, textStyle: { fontFamily: "Plus Jakarta Sans" } };
    const tip = { backgroundColor: c.card, borderColor: c.line, textStyle: { color: c.text, fontFamily: "Plus Jakarta Sans" }, confine: true, valueFormatter: full };
    if (m.kind === "Pie") {
      const data = m.categories.map((name, i) => ({ name, value: m.series[0].values[i] })).sort((a, b) => b.value - a.value);
      if (data.length > 6) data.splice(5, Infinity, { name: document.documentElement.lang === "id" ? "Lainnya" : "Other", value: data.slice(5).reduce((s, x) => s + x.value, 0) });
      return { ...base, tooltip: { ...tip, trigger: "item" }, series: [{ type: "pie", radius: ["48%", "72%"], center: ["50%", "50%"], data, itemStyle: { borderColor: c.card, borderWidth: 2, borderRadius: 4 }, label: { color: c.text, formatter: p => `${clip(p.name, 20)}\n${Math.round(p.percent)}%` }, labelLine: { lineStyle: { color: c.soft } } }] };
    }
    const bar = m.kind === "Bar", value = { type: "value", axisLabel: { color: c.soft, formatter: short }, splitLine: { lineStyle: { color: c.line } }, splitNumber: 4 };
    const category = { type: "category", data: m.categories, axisLabel: { color: bar ? c.text : c.soft, hideOverlap: true, formatter: s => clip(s, bar ? 24 : 14) }, axisLine: { lineStyle: { color: c.line } }, axisTick: { show: false }, inverse: bar, boundaryGap: bar || m.kind === "Column" };
    return {
      ...base, tooltip: { ...tip, trigger: "axis", axisPointer: { type: bar || m.kind === "Column" ? "shadow" : "line", shadowStyle: { color: c.soft, opacity: .08 }, lineStyle: { color: c.soft } } },
      legend: many ? { top: 0, left: 12, textStyle: { color: c.text }, icon: "roundRect", itemWidth: 12, itemHeight: 8 } : undefined,
      grid: { left: 14, right: 24, top: many ? 36 : 14, bottom: 10, containLabel: true }, xAxis: bar ? value : category, yAxis: bar ? category : value,
      series: m.series.map(s => bar || m.kind === "Column" ? { name: s.name, type: "bar", data: s.values, barMaxWidth: 26, barGap: "10%", itemStyle: { borderRadius: bar ? [0, 4, 4, 0] : [4, 4, 0, 0] } }
        : { name: s.name, type: "line", data: s.values, symbol: "circle", symbolSize: 8, showSymbol: false, lineStyle: { width: 2 }, areaStyle: m.kind === "Area" ? { opacity: .1 } : undefined })
    };
  }

  window.bagus = {
    // Chat: Enter sends (Shift+Enter is a new line), the box grows with the text, code blocks copy with their button.
    chatInit(log, input, copied) {
      if (input && !input.chat) {
        input.chat = true;
        const grow = () => { input.style.height = "auto"; input.style.height = Math.min(input.scrollHeight, 220) + "px"; };
        input.addEventListener("input", grow);
        input.addEventListener("keydown", e => { if (e.key === "Enter" && !e.shiftKey && !e.isComposing) { e.preventDefault(); input.form?.requestSubmit(); setTimeout(grow, 50); } });
      }
      if (log && !log.chat) {
        log.chat = true;
        log.addEventListener("click", async e => {
          const b = e.target.closest(".md-copy"); if (!b) return;
          const code = b.closest(".md-code")?.querySelector("pre")?.innerText ?? "";
          await this.copy(code); const was = b.textContent; b.textContent = copied; setTimeout(() => b.textContent = was, 1500);
        });
      }
    },
    chatScroll(log, input) { if (log) log.scrollTop = log.scrollHeight; if (input) { input.style.height = "auto"; input.style.height = Math.min(input.scrollHeight, 220) + "px"; } },
    focus(el) { el?.focus(); },
    async copy(text) {
      try { await navigator.clipboard.writeText(text); }
      catch { const t = document.createElement("textarea"); t.value = text; t.style.position = "fixed"; t.style.opacity = "0"; document.body.append(t); t.select(); document.execCommand("copy"); t.remove(); }
    },
    async chart(el, model, dark) {
      if (!el) return;
      while (!window.echarts) await new Promise(r => setTimeout(r, 30));
      let x = charts.get(el); const key = JSON.stringify([model, dark]);
      if (x?.key === key) return;
      if (!x) { x = { chart: echarts.init(el, null, { renderer: "svg" }) }; charts.set(el, x); resize.observe(el); }
      x.key = key; x.chart.setOption(option(model, dark), true);
    },
    chartDispose() { for (const [el, x] of charts) if (!el.isConnected) { resize.unobserve(el); x.chart.dispose(); charts.delete(el); } },
    print(frame, framed) { if (framed && frame?.contentWindow) { frame.contentWindow.focus(); frame.contentWindow.print(); } else print(); },
    hotkeys(ref) { this.ref = ref; if (this.bound) return; this.bound = true; addEventListener("keydown", e => { if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === "k") { e.preventDefault(); this.ref.invokeMethodAsync("OpenPalette"); } }); },
    warehouseDispose() { scene?.dispose(); scene = null; },
    // Passkeys: WebAuthn wants binary fields, the server speaks base64url.
    async passkeyCreate(options) {
      const o = typeof options === "string" ? JSON.parse(options) : options;
      o.challenge = unurl(o.challenge); o.user.id = unurl(o.user.id); (o.excludeCredentials || []).forEach(c => c.id = unurl(c.id));
      const c = await navigator.credentials.create({ publicKey: o });
      return JSON.stringify({ id: c.id, rawId: url(c.rawId), type: c.type, clientExtensionResults: c.getClientExtensionResults(),
        response: { attestationObject: url(c.response.attestationObject), clientDataJSON: url(c.response.clientDataJSON), transports: c.response.getTransports ? c.response.getTransports() : [] } });
    },
    async passkeyGet(options) {
      const o = typeof options === "string" ? JSON.parse(options) : options;
      o.challenge = unurl(o.challenge); (o.allowCredentials || []).forEach(c => c.id = unurl(c.id));
      const c = await navigator.credentials.get({ publicKey: o });
      return { id: c.id, rawId: url(c.rawId), type: c.type, clientExtensionResults: c.getClientExtensionResults(),
        response: { authenticatorData: url(c.response.authenticatorData), clientDataJSON: url(c.response.clientDataJSON), signature: url(c.response.signature), userHandle: c.response.userHandle ? url(c.response.userHandle) : null } };
    },
    warehouseTour(step) { return scene?.tour(step) ?? -1; },
    warehouseVr() { return scene?.vr(); },
    async warehouse(el, data, ref, dark) {
      this.warehouseDispose();
      const T = await import("./lib/three.min.js");
      let renderer; try { renderer = new T.WebGLRenderer({ antialias: true, preserveDrawingBuffer: true }); } catch { return null; }
      const size = () => [el.clientWidth, el.clientHeight], world = new T.Scene(), camera = new T.PerspectiveCamera(42, 1, .1, 200), controls = new T.OrbitControls(camera, renderer.domElement);
      world.background = new T.Color(dark ? "#141C2E" : "#F3F5FA"); renderer.setPixelRatio(Math.min(devicePixelRatio, 2)); renderer.shadowMap.enabled = true; el.replaceChildren(renderer.domElement);
      world.add(new T.HemisphereLight("#ffffff", dark ? "#24304a" : "#b8c2d8", 2.1)); const sun = new T.DirectionalLight("#fff3e2", 2.2); sun.position.set(12, 22, 8); sun.castShadow = true; sun.shadow.mapSize.set(2048, 2048); Object.assign(sun.shadow.camera, { left: -22, right: 22, top: 22, bottom: -22 }); world.add(sun);
      const gx = 2.6, gz = 1.5, gy = 1.15, w = 1.3, h = .95, d = 1.2, maxX = Math.max(...data.bins.map(b => b.x)), maxY = Math.max(...data.bins.map(b => b.y)), maxZ = Math.max(...data.bins.map(b => b.z)), cx = maxX * gx / 2, cz = maxZ * gz / 2;
      const floor = new T.Mesh(new T.PlaneGeometry(maxX * gx + 7, maxZ * gz + 6), new T.MeshStandardMaterial({ color: dark ? "#1c2740" : "#dfe5f0", roughness: .95 })); floor.rotation.x = -Math.PI / 2; floor.position.set(cx, 0, cz); floor.receiveShadow = true; world.add(floor);
      const steel = new T.MeshStandardMaterial({ color: "#C9772B", roughness: .6 }), shelf = new T.MeshStandardMaterial({ color: dark ? "#4a5878" : "#8f9cb8", roughness: .7 });
      for (let x = 0; x <= maxX; x++) {
        for (let z = 0; z <= maxZ + 1; z++) for (const s of [-1, 1]) { const p = new T.Mesh(new T.BoxGeometry(.07, (maxY + 1) * gy + .1, .07), steel); p.position.set(x * gx + s * (w / 2 + .08), ((maxY + 1) * gy + .1) / 2, (z - .5) * gz); p.castShadow = true; world.add(p); }
        for (let y = 0; y <= maxY; y++) { const p = new T.Mesh(new T.BoxGeometry(w + .2, .05, (maxZ + 1) * gz), shelf); p.position.set(x * gx, y * gy + .07, cz); p.receiveShadow = true; world.add(p); }
      }
      const low = new T.Color("#cfdaf5"), mid = new T.Color("#2b59c3"), high = new T.Color("#16254a"), bins = [], edge = new T.LineBasicMaterial({ color: dark ? "#6b7da6" : "#9aa8c6" });
      for (const b of data.bins) {
        const f = b.capacity > 0 ? Math.min(1, b.qty / b.capacity) : 0, height = Math.max(.04, h * f), at = [b.x * gx, b.y * gy + .1, b.z * gz];
        const color = f < .5 ? low.clone().lerp(mid, f * 2) : mid.clone().lerp(high, (f - .5) * 2);
        const box = new T.Mesh(new T.BoxGeometry(w - .12, height, d), new T.MeshStandardMaterial({ color, roughness: .75 })); box.position.set(at[0], at[1] + height / 2, at[2]); box.castShadow = box.receiveShadow = f > 0; box.userData = b; world.add(box); bins.push(box);
        const line = new T.LineSegments(new T.EdgesGeometry(new T.BoxGeometry(w - .12, h, d)), edge); line.position.set(at[0], at[1] + h / 2, at[2]); line.material.transparent = true; line.material.opacity = .45; world.add(line);
      }
      const frame = () => { const [a, b] = size(); if (!a) return; renderer.setSize(a, b); camera.aspect = a / b; camera.updateProjectionMatrix(); };
      camera.position.set(cx + maxX * gx * .55 + 2, 7.2, cz + maxZ * gz + 5); controls.target.set(cx, 1.4, cz); controls.maxPolarAngle = Math.PI / 2.05; controls.enableDamping = !still; controls.minDistance = 4; controls.maxDistance = 45; frame();
      const ray = new T.Raycaster(); let picked, down;
      renderer.domElement.addEventListener("pointerdown", e => down = [e.clientX, e.clientY]);
      renderer.domElement.addEventListener("pointerup", e => { if (!down || Math.hypot(e.clientX - down[0], e.clientY - down[1]) > 4) return; const r = renderer.domElement.getBoundingClientRect(); ray.setFromCamera(new T.Vector2((e.clientX - r.left) / r.width * 2 - 1, 1 - (e.clientY - r.top) / r.height * 2), camera); const hit = ray.intersectObjects(bins)[0]?.object; picked?.material.emissive.set(0); if (hit) { hit.material.emissive.set("#7a3f0c"); ref.invokeMethodAsync("Select", hit.userData.code); } picked = hit; });
      // The tour: a stop in each aisle at eye height, looking along the rack. On a screen the camera glides there; in a headset the
      // rig jumps (gliding makes people sick) and the trigger moves to the next stop.
      const eye = 1.6, stops = [];
      for (let x = -1; x <= maxX; x++) stops.push({ at: new T.Vector3(x * gx + gx / 2, eye, cz - (maxZ + 1) * gz / 2 - .6), look: new T.Vector3(x * gx + gx / 2, eye - .3, cz + (maxZ + 1) * gz / 2) });
      const rig = new T.Group(); world.add(rig); let stop = -1, glide = null, session = null;
      const go = i => {
        stop = (i + stops.length) % stops.length; const s = stops[stop];
        if (session) { rig.position.set(s.at.x, 0, s.at.z); rig.lookAt(s.look.x, 0, s.look.z); rig.rotateY(Math.PI); return stop; }
        glide = { from: camera.position.clone(), fromTarget: controls.target.clone(), to: s.at, toTarget: s.look, t: 0 }; controls.minDistance = .1; return stop;
      };
      renderer.xr.enabled = true;
      for (const n of [0, 1]) renderer.xr.getController(n).addEventListener("select", () => go(stop + 1));
      let vr = false; try { vr = !!navigator.xr && await navigator.xr.isSessionSupported("immersive-vr"); } catch { }
      const ro = new ResizeObserver(frame); ro.observe(el);
      let last = performance.now();
      renderer.setAnimationLoop(now => {
        const dt = Math.min(.1, (now - last) / 1000); last = now;
        if (glide) { glide.t = Math.min(1, glide.t + dt / (still ? .01 : 1.2)); const k = glide.t * glide.t * (3 - 2 * glide.t); camera.position.lerpVectors(glide.from, glide.to, k); controls.target.lerpVectors(glide.fromTarget, glide.toTarget, k); if (glide.t === 1) glide = null; }
        if (!session) controls.update(); renderer.render(world, camera);
      });
      scene = {
        tour: step => go(stop < 0 && step < 0 ? 0 : stop + step),
        async vr() {
          if (session) { await session.end(); return; }
          session = await navigator.xr.requestSession("immersive-vr", { optionalFeatures: ["local-floor"] });
          rig.add(camera); session.addEventListener("end", () => { session = null; world.attach(camera); rig.position.set(0, 0, 0); rig.rotation.set(0, 0, 0); });
          await renderer.xr.setSession(session); go(Math.max(0, stop));
        },
        dispose() { session?.end(); ro.disconnect(); renderer.setAnimationLoop(null); controls.dispose(); world.traverse(o => { o.geometry?.dispose(); o.material?.dispose?.(); }); renderer.dispose(); el.replaceChildren(); }
      };
      return { stops: stops.length, vr };
    }
  };
  function url(buffer) { return btoa(String.fromCharCode(...new Uint8Array(buffer))).replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/, ""); }
  function unurl(text) { const b = atob(text.replace(/-/g, "+").replace(/_/g, "/") + "=".repeat((4 - text.length % 4) % 4)); return Uint8Array.from(b, c => c.charCodeAt(0)).buffer; }
  document.addEventListener("click", async e => {
    const key = e.target.closest("#passkey-login"); if (!key) return;
    const error = document.getElementById("passkey-error"); error.hidden = true; error.className = "";
    try {
      const start = await (await fetch("/account/passkey/options", { method: "POST" })).json();
      const answer = await window.bagus.passkeyGet(start.options);
      const done = await fetch("/account/passkey/login", { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify({ ticket: start.ticket, answer, returnUrl: key.dataset.returnUrl }) });
      if (!done.ok) throw new Error();
      location.href = (await done.json()).url;
    } catch { error.className = "form-error"; error.hidden = false; }
  });
  document.addEventListener("click", e => { const b = e.target.closest("[data-user]"); if (b) { userName.value = b.dataset.user; password.value = b.dataset.password; password.form.requestSubmit(); } });
})();
