// Yönetici girişi: form fetch ile (yanit=json) gönderilir. Gönderir göndermez rozetteki kurt uyanır (çömelir).
// Giriş doğruysa kurt yarım saniyede beyazdan maviye döner, mavi hâli kısa bir an görünür, sonra yönlendirilir.
// Bu sürede açılacak sayfanın dosyaları (parent'ta harita) önbelleğe indirilir. Giriş yanlışsa kurt yerine oturur.
// JS yoksa ya da beklenmeyen bir yanıt gelirse form normal POST ile gönderilir.
(function () {
    "use strict";

    var form = document.getElementById("tg-form");
    if (!form || !window.fetch || !window.FormData || !window.Promise) return;

    var button = document.getElementById("tg-submit");
    var status = document.getElementById("tg-status");
    var errorBox = document.getElementById("tg-error");
    var password = form.querySelector("input[type='password']");
    var howl = document.querySelector(".tg-badge .tg-howl");
    var reduce = window.matchMedia("(prefers-reduced-motion: reduce)");
    var canAnimate = typeof Element.prototype.animate === "function" && !!howl;

    var WAKE_MS = 260;        // uyanış: kurt çömelir
    var TINT_MS = 500;        // kurt beyazdan maviye döner
    var HOLD_MS = 250;        // mavi kurt bu kadar görünür, sonra gidilir
    var PRELOAD_MS = 700;     // renk değişiminden sonra indirme için en çok bekleme
    var REDUCED_WAIT = 800;   // hareket yoksa/azaltılmışsa indirme için en çok bekleme
    var SAFETY_MS = 5000;     // bir sebeple takılırsa yine de gidilir
    var CROUCH = "translate(0px, 3px) rotate(-6deg) scale(1.02, 0.94)";
    var WOLF_BLUE = "#0B6FA8"; // rozetteki kurdun döndüğü mavi (rozet zemininden koyu, kaybolmasın)
    var MAX_FETCH = 6;
    var BIG_VARIANT_OVER = 1700; // teskilat-map-25d.js ile aynı: kutu × DPR bundan büyükse 3200'lük görsel

    var busy = false;
    var wakeAnim = null;
    var live = [];

    Array.prototype.forEach.call(document.querySelectorAll(".tg-badge [data-pivot]"), function (el) {
        var at = (el.getAttribute("data-pivot") || "").trim().split(/[\s,]+/);
        if (at.length === 2) el.style.transformOrigin = at[0] + "px " + at[1] + "px";
    });

    function wait(ms) {
        return new Promise(function (resolve) { setTimeout(resolve, Math.max(0, ms)); });
    }

    function animate(el, frames, options) {
        var anim = el.animate(frames, options);
        live.push(anim);
        return anim;
    }

    function stopAll() {
        live.forEach(function (anim) { anim.cancel(); });
        live = [];
        wakeAnim = null;
    }

    // ------------------------------------------------------------------ hareket

    function wake() {
        if (!canAnimate || reduce.matches) return;
        wakeAnim = animate(howl, [
            { transform: "none" },
            { transform: CROUCH }
        ], { duration: WAKE_MS, easing: "cubic-bezier(.3,.7,.4,1)", fill: "forwards" });
    }

    function settle() {
        if (!wakeAnim) return;
        var anim = wakeAnim;
        wakeAnim = null;
        anim.reverse();
        anim.finished.then(function () { anim.cancel(); }, function () { });
    }

    // Kurdun bütün parçaları yarım saniyede maviye döner; söz bitince yerine gelir.
    function tint() {
        var parts = howl.querySelectorAll("path, circle, ellipse, polygon");
        var last = null;
        Array.prototype.forEach.call(parts, function (shape) {
            last = animate(shape, [{ fill: "#ffffff" }, { fill: WOLF_BLUE }], { duration: TINT_MS, easing: "ease-in-out", fill: "forwards" });
        });
        return last ? last.finished.catch(function () { }) : Promise.resolve();
    }

    // ------------------------------------------------------------------ önceden indirme

    function mapSuffix() {
        var w = window.innerWidth;
        var h = window.innerHeight;
        var box = w / h <= 16 / 9 ? w : (h - 72) * 16 / 9; // AreaMap sizes: calc((100vh - 4.5rem) * 1.7778)
        return box * (window.devicePixelRatio || 1) > BIG_VARIANT_OVER ? "" : "-1600";
    }

    function preload(list, mapBase) {
        var queue = (list || []).map(function (url) {
            return { url: url, prio: "high", districts: /districts\.json$/.test(url) };
        });
        var suffix = mapBase ? mapSuffix() : "";
        if (mapBase) {
            queue.unshift(
                { url: mapBase + "map_full" + suffix + ".webp", prio: "high" },
                { url: mapBase + "base_shadow" + suffix + ".webp", prio: "high" });
        }

        function addDistricts(text) {
            var pattern = /"slug"\s*:\s*"([^"]+)"/g;
            var match;
            while ((match = pattern.exec(text))) {
                queue.push({ url: mapBase + match[1] + "_full" + suffix + ".webp", prio: "low" });
                queue.push({ url: mapBase + match[1] + "_pit" + suffix + ".webp", prio: "low" });
            }
        }

        return new Promise(function (resolve) {
            var active = 0;

            function get(item) {
                // Gövde sonuna kadar okunur ki yanıt HTTP önbelleğine yazılsın.
                return fetch(item.url, { credentials: "same-origin", priority: item.prio }).then(function (response) {
                    if (!response.ok) return null;
                    if (item.districts && mapBase) return response.text().then(addDistricts);
                    return response.arrayBuffer();
                });
            }

            function after() {
                active--;
                next();
            }

            function next() {
                while (active < MAX_FETCH && queue.length) {
                    active++;
                    get(queue.shift()).then(after, after);
                }
                if (active === 0 && queue.length === 0) resolve();
            }

            next();
        });
    }

    // ------------------------------------------------------------------ form

    function say(text) {
        if (status) status.textContent = text;
    }

    function showError(message) {
        if (!errorBox) return;
        errorBox.textContent = "";
        var list = document.createElement("ul");
        var item = document.createElement("li");
        item.textContent = message;
        list.appendChild(item);
        errorBox.appendChild(list);
    }

    function setBusy(on) {
        busy = on;
        form.classList.toggle("is-busy", on);
        if (button) {
            button.disabled = on;
            button.textContent = on ? "Giriş yapılıyor…" : "Giriş yap";
        }
    }

    function fail(message) {
        settle();
        setBusy(false);
        say("");
        showError(message || "Geçersiz giriş denemesi.");
        if (password) {
            password.value = "";
            password.focus();
        }
    }

    function fallback(error) {
        if (window.console) console.warn("[giriş] JSON girişi olmadı, form normal gönderiliyor:", error);
        stopAll();
        setBusy(false);
        form.submit();
    }

    function succeed(result) {
        var target = result.redirect || "/teskilat-alani";
        say(result.map ? "Giriş başarılı. Harita hazırlanıyor…" : "Giriş başarılı, yönlendiriliyor…");
        var loading = preload(result.preload, result.map);
        var gone = false;
        function go() {
            if (gone) return;
            gone = true;
            window.location.assign(target);
        }

        if (!canAnimate || reduce.matches) {
            Promise.race([loading, wait(REDUCED_WAIT)]).then(go);
            return;
        }

        // Uyanış bitince kurt maviye döner; mavi hâli görününce (ve indirme bitince ya da süre dolunca) gidilir.
        var woke = wakeAnim ? wakeAnim.finished.catch(function () { }) : Promise.resolve();
        woke.then(tint).then(function () {
            return Promise.all([wait(HOLD_MS), Promise.race([loading, wait(PRELOAD_MS)])]);
        }).then(go, go);
        wait(SAFETY_MS).then(go);
    }

    form.addEventListener("submit", function (event) {
        event.preventDefault();
        if (busy) return;

        var data = new FormData(form);
        data.append("yanit", "json");
        if (errorBox) errorBox.textContent = "";
        setBusy(true);
        wake();

        fetch(form.action || window.location.href, {
            method: "POST",
            body: data,
            credentials: "same-origin",
            headers: { "Accept": "application/json" }
        }).then(function (response) {
            if (response.status === 429) {
                return { ok: false, error: "Çok fazla deneme yapıldı. Bir dakika sonra tekrar deneyin." };
            }
            var type = response.headers.get("Content-Type") || "";
            if (!response.ok || type.indexOf("application/json") === -1) throw new Error("beklenmeyen yanıt: " + response.status + " " + type);
            return response.json();
        }).then(function (result) {
            if (result && result.ok) succeed(result);
            else fail(result && result.error);
        }).catch(fallback);
    });

    // Geri tuşuyla önbellekten dönülürse sayfa ilk hâline gelsin.
    window.addEventListener("pageshow", function (event) {
        if (!event.persisted) return;
        stopAll();
        setBusy(false);
        say("");
    });
})();
