(function () {
    var dataEl = document.getElementById("teskilat-dialog-data");
    var root = document.getElementById("teskilat-dialog");
    var frame = root ? root.querySelector(".teskilat-dialog__frame") : null;
    if (!dataEl || !root || !frame) return;

    var districts = [];
    try {
        districts = JSON.parse(dataEl.textContent || "[]");
    } catch (error) {
        districts = [];
    }
    var bySlug = {};
    districts.forEach(function (district) {
        if (district && district.slug) bySlug[district.slug] = district;
    });

    var titleEl = document.getElementById("teskilat-dialog-title");
    var stateEl = document.getElementById("teskilat-dialog-state");
    var badgeEl = document.getElementById("teskilat-dialog-badge");
    var tasksEl = document.getElementById("teskilat-dialog-tasks");
    var bodyEl = document.getElementById("teskilat-dialog-body");
    var errorEl = document.getElementById("teskilat-dialog-error");
    var noteEl = document.getElementById("teskilat-dialog-note");
    var backEl = document.getElementById("teskilat-dialog-back");
    var closeEl = document.getElementById("teskilat-dialog-close");
    var form = document.getElementById("teskilat-dialog-composer");
    var input = form ? form.querySelector("input[name='body']") : null;
    if (input && !input.getAttribute("placeholder")) input.placeholder = "Mesajınızı buraya yazın...";
    var actionsEl = document.getElementById("teskilat-dialog-actions");
    var voiceBtn = document.getElementById("teskilat-dialog-voice");
    var fileBtn = document.getElementById("teskilat-dialog-file-button");
    var fileInput = document.getElementById("teskilat-dialog-file");
    var mode = "";
    var current = null;
    var archiveRow = null;
    var sending = false;
    var lastFocus = null;
    var recorder = null;
    var recording = false;
    var discardVoice = false;

    function lock(on) {
        document.documentElement.classList.toggle("teskilat-dialog-open", on);
        document.body.classList.toggle("teskilat-dialog-open", on);
    }

    function showError(text) {
        if (!errorEl) return;
        errorEl.hidden = !text;
        errorEl.textContent = text || "";
    }

    function setState(text, cable) {
        stateEl.textContent = text || "";
        stateEl.className = "teskilat-dialog__state" + (cable ? " teskilat-dialog__state--" + cable : "");
    }

    function clearTasks() {
        while (tasksEl.firstChild) tasksEl.removeChild(tasksEl.firstChild);
    }

    function markOf(name) {
        var parts = String(name || "").trim().split(/\s+/).filter(Boolean);
        if (!parts.length) return "•";
        var first = parts[0];
        var second = parts.length > 1 ? parts[1] : "";
        var letters = first.charAt(0) + (second ? second.charAt(0) : (first.charAt(1) || ""));
        return letters.toLocaleUpperCase("tr");
    }

    function dayLabel(at) {
        var key = String(at || "").slice(0, 10);
        if (key.length < 10) return "";
        var now = new Date();
        var month = String(now.getMonth() + 1).padStart(2, "0");
        var day = String(now.getDate()).padStart(2, "0");
        if (key === now.getFullYear() + "-" + month + "-" + day) return "Bugün";
        return key.slice(8, 10) + "." + key.slice(5, 7) + "." + key.slice(0, 4);
    }

    function paintMeta(task) {
        var meta = document.getElementById("teskilat-dialog-meta");
        if (!meta && actionsEl && actionsEl.parentNode) {
            meta = document.createElement("p");
            meta.id = "teskilat-dialog-meta";
            meta.className = "teskilat-dialog__meta";
            actionsEl.parentNode.insertBefore(meta, actionsEl.nextSibling);
        }
        if (!meta) return;
        if (!task) {
            meta.hidden = true;
            meta.textContent = "";
            return;
        }
        meta.hidden = false;
        meta.textContent = "Son tarih: " + (task.due || "Son tarih yok") + "  ·  Durum: " + (task.state || "");
    }

    function renderMessages(lines, emptyText) {
        while (bodyEl.firstChild) bodyEl.removeChild(bodyEl.firstChild);
        if (!lines || !lines.length) {
            var empty = document.createElement("p");
            empty.className = "teskilat-district__empty";
            empty.textContent = emptyText;
            bodyEl.appendChild(empty);
            return;
        }
        var list = document.createElement("ol");
        list.className = "teskilat-dialog__lines";
        var lastDay = "";
        lines.forEach(function (line) {
            var label = dayLabel(line.at);
            if (label && label !== lastDay) {
                lastDay = label;
                var split = document.createElement("li");
                split.className = "teskilat-dialog__day";
                split.textContent = label;
                list.appendChild(split);
            }
            var item = document.createElement("li");
            item.className = "teskilat-dialog__bubble " + (line.own ? "teskilat-dialog__bubble--own" : "teskilat-dialog__bubble--theirs");
            var who = document.createElement("span");
            who.className = "teskilat-dialog__who";
            var avatar = document.createElement("span");
            avatar.className = "teskilat-dialog__avatar";
            avatar.textContent = markOf(line.sender);
            var name = document.createElement("span");
            name.textContent = line.sender || "";
            who.appendChild(avatar);
            who.appendChild(name);
            item.appendChild(who);
            if (line.body) {
                var text = document.createElement("p");
                text.textContent = line.body;
                item.appendChild(text);
            }
            appendAttachment(item, line);
            var foot = document.createElement("span");
            foot.className = "teskilat-dialog__foot";
            var time = document.createElement("time");
            time.textContent = line.time || "";
            if (line.at) time.dateTime = line.at;
            foot.appendChild(time);
            if (line.own) {
                var ticks = document.createElement("span");
                ticks.className = "teskilat-dialog__ticks";
                ticks.setAttribute("aria-hidden", "true");
                ticks.textContent = "✓✓";
                foot.appendChild(ticks);
            }
            item.appendChild(foot);
            list.appendChild(item);
        });
        bodyEl.appendChild(list);
        bodyEl.scrollTop = bodyEl.scrollHeight;
    }

    function selectedLive(district) {
        var live = district.live || [];
        if (!live.length) return null;
        var found = null;
        if (district.selectedId) {
            live.forEach(function (task) {
                if (task.id === district.selectedId) found = task;
            });
        }
        return found || live[0];
    }

    function renderLive(district) {
        mode = "live";
        current = district;
        backEl.hidden = true;
        if (noteEl) noteEl.hidden = true;
        form.hidden = false;
        showError("");
        badgeEl.textContent = district.monogram || "";
        titleEl.textContent = district.name || "";
        clearTasks();
        var task = selectedLive(district);
        if (!task) {
            setState("", "");
            form.hidden = true;
            showActions(null);
            paintMeta(null);
            renderMessages([], "Aktif görev yok.");
            return;
        }
        district.selectedId = task.id;
        setState(task.title + " · " + task.state, task.cable);
        if ((district.live || []).length > 1) {
            district.live.forEach(function (item) {
                var button = document.createElement("button");
                button.type = "button";
                button.className = "teskilat-dialog__task";
                button.textContent = item.title;
                button.setAttribute("aria-label", item.title + " " + item.state);
                if (item.id === task.id) button.setAttribute("aria-current", "true");
                button.addEventListener("click", function () {
                    district.selectedId = item.id;
                    renderLive(district);
                });
                tasksEl.appendChild(button);
            });
        }
        renderMessages(task.messages || [], "Bu görevde ileti yok.");
        paintMeta(task);
        showActions(task);
        markSeen(district, task);
        if (input) input.focus({ preventScroll: true });
        if (window.TeskilatPano && window.TeskilatPano.note) window.TeskilatPano.note(task);
    }

    function renderArchiveList(district) {
        mode = "archive";
        current = district;
        backEl.hidden = true;
        if (noteEl) noteEl.hidden = true;
        form.hidden = true;
        showError("");
        badgeEl.textContent = district.monogram || "";
        titleEl.textContent = district.name || "";
        setState("Arşiv", "");
        archiveRow = null;
        showActions(null);
        paintMeta(null);
        clearTasks();
        while (bodyEl.firstChild) bodyEl.removeChild(bodyEl.firstChild);
        var rows = district.archive || [];
        if (!rows.length) {
            var empty = document.createElement("p");
            empty.className = "teskilat-district__empty";
            empty.textContent = "Arşiv boş.";
            bodyEl.appendChild(empty);
            return;
        }
        var list = document.createElement("ul");
        list.className = "teskilat-dialog__list";
        rows.forEach(function (row) {
            var item = document.createElement("li");
            var button = document.createElement("button");
            button.type = "button";
            button.className = "teskilat-dialog__card";
            var heading = document.createElement("span");
            heading.className = "teskilat-dialog__card-title";
            heading.textContent = row.title || "";
            var completed = document.createElement("time");
            completed.className = "teskilat-dialog__card-completed";
            completed.textContent = row.completed || "";
            if (row.completedAt) completed.dateTime = row.completedAt;
            var preview = document.createElement("span");
            preview.className = "teskilat-dialog__card-preview";
            preview.textContent = row.preview || "";
            var state = document.createElement("span");
            state.className = "teskilat-dialog__card-state teskilat-dialog__state--" + (row.cable || "bitti");
            state.textContent = row.state || "";
            button.appendChild(heading);
            button.appendChild(completed);
            if (row.preview) button.appendChild(preview);
            button.appendChild(state);
            button.addEventListener("click", function () {
                renderArchiveThread(district, row);
            });
            item.appendChild(button);
            list.appendChild(item);
        });
        bodyEl.appendChild(list);
        bodyEl.scrollTop = 0;
    }

    function renderArchiveThread(district, row) {
        mode = "thread";
        current = district;
        backEl.hidden = false;
        if (noteEl) noteEl.hidden = false;
        form.hidden = true;
        showError("");
        badgeEl.textContent = district.monogram || "";
        titleEl.textContent = district.name || "";
        setState((row.title || "") + " · " + (row.state || ""), row.cable || "bitti");
        archiveRow = row;
        showActions(row);
        paintMeta(row);
        clearTasks();
        renderMessages(row.messages || [], "Bu görevde ileti yok.");
        bodyEl.scrollTop = 0;
        backEl.focus();
    }

    function open(slug, live) {
        var district = bySlug[slug];
        if (!district) return;
        lastFocus = document.activeElement;
        root.hidden = false;
        lock(true);
        if (live) renderLive(district);
        else renderArchiveList(district);
    }

    var pendingAct = "";
    var confirmEl = document.createElement("div");
    confirmEl.className = "teskilat-dialog__confirm";
    confirmEl.hidden = true;
    confirmEl.setAttribute("role", "group");
    confirmEl.setAttribute("aria-labelledby", "teskilat-dialog-confirm-text");
    confirmEl.innerHTML = "<p id=\"teskilat-dialog-confirm-text\"></p><button type=\"button\" data-confirm=\"vazgec\">Vazgeç</button><button type=\"button\" data-confirm=\"evet\">Sil</button>";
    if (actionsEl && actionsEl.parentNode) actionsEl.parentNode.insertBefore(confirmEl, actionsEl);

    function hideConfirm() {
        pendingAct = "";
        confirmEl.hidden = true;
    }

    function askConfirm(act, text, yesLabel) {
        pendingAct = act;
        confirmEl.querySelector("p").textContent = text;
        confirmEl.querySelector("[data-confirm='evet']").textContent = yesLabel;
        confirmEl.hidden = false;
        var cancel = confirmEl.querySelector("[data-confirm='vazgec']");
        if (cancel) cancel.focus();
    }

    confirmEl.addEventListener("click", function (event) {
        var button = event.target.closest("[data-confirm]");
        if (!button) return;
        var act = pendingAct;
        var yes = button.getAttribute("data-confirm") === "evet";
        hideConfirm();
        if (!yes || !act) {
            if (actionsEl) {
                var back = actionsEl.querySelector("[data-act='" + act + "']");
                if (back) back.focus();
            }
            return;
        }
        if (act === "arsiv-devam" || act === "arsiv-sil") {
            postArchive(act);
            return;
        }
        postAction(act);
    });

    function close() {
        discardVoice = true;
        if (recorder && recorder.state === "recording") recorder.stop();
        hideConfirm();
        root.hidden = true;
        lock(false);
        mode = "";
        current = null;
        archiveRow = null;
        sending = false;
        showError("");
        showActions(null);
        if (input) input.value = "";
        if (fileInput) fileInput.value = "";
        if (lastFocus && lastFocus.focus) lastFocus.focus();
    }

    function showActions(task) {
        if (!actionsEl) return;
        var live = mode === "live" && !!task;
        var archived = mode === "thread" && !!task;
        actionsEl.hidden = !live && !archived;
        actionsEl.classList.toggle("is-archive", archived);
        Array.prototype.forEach.call(actionsEl.querySelectorAll("[data-act]"), function (button) {
            var act = button.getAttribute("data-act");
            var on = false;
            if (live) {
                if (task.suspended) on = act === "sil" || act === "devam";
                else on = act === "bitir" || act === "askiya" || act === "sil";
            } else if (archived) {
                on = act === "arsiv-devam";
            }
            button.hidden = !on;
        });
    }

    function markSeen(district, task) {
        if (!district || !task || !task.id) return;
        var had = (task.unread || 0) > 0;
        task.unread = 0;
        if (had) announce(district);
        var params = new URLSearchParams();
        params.set("__RequestVerificationToken", tokenValue());
        fetch("/teskilat-alani/ilce/" + encodeURIComponent(district.slug) + "/gorev/" + task.id + "/goruldu", {
            method: "POST",
            headers: {
                "Content-Type": "application/x-www-form-urlencoded;charset=UTF-8",
                "Accept": "application/json"
            },
            body: params.toString()
        }).catch(function () { });
    }

    function tokenValue() {
        var tokenInput = form ? form.querySelector("input[name='__RequestVerificationToken']") : null;
        if (!tokenInput) tokenInput = document.querySelector("input[name='__RequestVerificationToken']");
        return tokenInput ? tokenInput.value : "";
    }

    function appendAttachment(item, line) {
        if (!line.url) return;
        var type = line.contentType || "";
        if (line.kind === "voice" || type.indexOf("audio/") === 0) {
            var audio = document.createElement("audio");
            audio.controls = true;
            audio.preload = "none";
            audio.src = line.url;
            item.appendChild(audio);
            return;
        }
        if (line.kind !== "media") return;
        if (type.indexOf("image/") === 0) {
            var img = document.createElement("img");
            img.src = line.url;
            img.alt = line.name || "Görsel";
            item.appendChild(img);
            return;
        }
        if (type.indexOf("video/") === 0) {
            var video = document.createElement("video");
            video.controls = true;
            video.preload = "none";
            video.src = line.url;
            item.appendChild(video);
            return;
        }
        var link = document.createElement("a");
        link.href = line.url;
        link.textContent = line.name || "Dosya";
        item.appendChild(link);
    }

    function previewOf(task) {
        var lines = task.messages || [];
        if (!lines.length) return "";
        var last = lines[lines.length - 1];
        var text = String(last.body || "").replace(/\s+/g, " ").trim();
        if (!text && last.kind === "voice") return "Ses kaydı";
        if (!text && last.name) return last.name;
        if (text.length > 80) return text.slice(0, 77).trim() + "…";
        return text;
    }

    // Haritadaki görev kartları (teskilat-map-25d.js) bu olayla yenilenir.
    function announce(district) {
        document.dispatchEvent(new CustomEvent("teskilat:tasks", { detail: { slug: district.slug, district: district } }));
    }

    function shiftArchive(slug, delta) {
        var card = document.getElementById("ilce-" + slug);
        if (!card) return;
        var badge = card.querySelector(".teskilat-board__archive-count");
        if (!badge) return;
        var n = parseInt(badge.textContent, 10);
        if (!isFinite(n)) n = 0;
        n = Math.max(0, n + delta);
        badge.textContent = String(n);
        badge.setAttribute("aria-label", "Arşiv " + n);
    }

    function bumpArchive(slug) {
        shiftArchive(slug, 1);
    }

    function applyRunning(task, payload) {
        if (!payload || payload.cable !== "suruyor" || task.cable === "suruyor" || task.suspended) return;
        task.cable = "suruyor";
        task.state = payload.state || "Sürüyor";
        setState((task.title || "") + " · " + task.state, task.cable);
        if (window.TeskilatPool && window.TeskilatPool.setKind) window.TeskilatPool.setKind(task.id, "suruyor");
        var row = document.getElementById("gorev-" + task.id);
        if (row) {
            var count = row.querySelector(".ilce-count");
            var summary = row.querySelector(".ilce-summary");
            var seal = row.querySelector(".gorev-seal");
            if (count) count.textContent = task.state;
            if (summary) summary.textContent = task.state;
            if (seal) {
                seal.className = "gorev-seal gorev-seal--suruyor";
                seal.textContent = task.state;
            }
        }
        var seals = document.querySelectorAll(".pano-strip__seals li");
        Array.prototype.forEach.call(seals, function (item) {
            var label = item.querySelector("span");
            var value = item.querySelector("strong");
            if (!label || !value) return;
            var n = parseInt(value.textContent, 10);
            if (!isFinite(n)) return;
            if (label.textContent === "Sürüyor") value.textContent = String(n + 1);
            if (label.textContent === "Verildi") value.textContent = String(Math.max(0, n - 1));
        });
    }

    function rememberLine(task, payload) {
        task.messages = task.messages || [];
        task.messages.push({
            sender: payload.sender,
            body: payload.body || "",
            time: payload.time,
            at: payload.at,
            own: true,
            kind: payload.kind || "",
            name: payload.name || "",
            url: payload.url || "",
            contentType: payload.contentType || ""
        });
    }

    if (closeEl) closeEl.addEventListener("click", close);
    if (backEl) {
        backEl.addEventListener("click", function () {
            if (current) renderArchiveList(current);
        });
    }
    root.addEventListener("click", function (event) {
        if (event.target === root) close();
    });
    document.addEventListener("keydown", function (event) {
        if (event.key === "Escape" && !root.hidden) {
            if (!confirmEl.hidden) {
                hideConfirm();
                return;
            }
            close();
        }
    });
    function postMessage(file, field) {
        if (sending || mode !== "live" || !current) return;
        var task = selectedLive(current);
        if (!task) return;
        var district = current;
        var data = new FormData();
        data.append("__RequestVerificationToken", tokenValue());
        data.append("body", input ? input.value : "");
        data.append("yanit", "json");
        if (file && field) data.append(field, file, file.name || "ek");
        sending = true;
        var endpoint = document.body.classList.contains("teskilat-ilce")
            ? "/teskilat-alani/gorevler/" + task.id + "/ileti"
            : "/teskilat-alani/ilce/" + encodeURIComponent(current.slug) + "/gorev/" + task.id;
        fetch(endpoint, {
            method: "POST",
            headers: { "Accept": "application/json" },
            body: data
        }).then(function (response) {
            return response.json();
        }).then(function (payload) {
            sending = false;
            if (!payload || !payload.ok) {
                showError(payload && payload.error ? payload.error : "");
                return;
            }
            showError("");
            if (input) input.value = "";
            if (fileInput) fileInput.value = "";
            rememberLine(task, payload);
            applyRunning(task, payload);
            announce(district);
            renderMessages(task.messages, "Bu görevde ileti yok.");
        }).catch(function () {
            sending = false;
        });
    }

    function postAction(act) {
        if (sending || mode !== "live" || !current) return;
        var task = selectedLive(current);
        if (!task) return;
        var district = current;
        var params = new URLSearchParams();
        params.set("__RequestVerificationToken", tokenValue());
        params.set("yanit", "json");
        sending = true;
        fetch("/teskilat-alani/ilce/" + encodeURIComponent(district.slug) + "/gorev/" + task.id + "/" + act, {
            method: "POST",
            headers: {
                "Content-Type": "application/x-www-form-urlencoded;charset=UTF-8",
                "Accept": "application/json"
            },
            body: params.toString()
        }).then(function (response) {
            return response.json();
        }).then(function (payload) {
            sending = false;
            if (!payload || !payload.ok) {
                showError(payload && payload.error ? payload.error : "");
                return;
            }
            showError("");
            if (act === "bitir") applyFinish(district, task, payload);
            else if (act === "askiya") applySuspend(district, task);
            else if (act === "devam") applyResume(district, task, payload);
            else if (act === "sil") applyDelete(district, task);
        }).catch(function () {
            sending = false;
        });
    }

    function applyFinish(district, task, payload) {
        district.archive = district.archive || [];
        district.archive.unshift({
            id: task.id,
            title: task.title,
            completed: payload.completed || "",
            completedAt: payload.completedAt || "",
            given: task.given || "",
            due: task.due || "",
            late: !!task.late,
            preview: previewOf(task),
            state: "Bitti",
            cable: "bitti",
            messages: task.messages || []
        });
        district.live = (district.live || []).filter(function (item) { return item.id !== task.id; });
        bumpArchive(district.slug);
        announce(district);
        if (window.TeskilatPool) window.TeskilatPool.drop(district.slug, task.id);
        if (!district.live.length) {
            close();
            return;
        }
        district.selectedId = district.live[0].id;
        renderLive(district);
    }

    function applySuspend(district, task) {
        task.suspended = true;
        announce(district);
        if (window.TeskilatPool) window.TeskilatPool.suspend(district.slug, task.id, task.title, district.name, district.monogram);
        renderLive(district);
    }

    function applyResume(district, task, payload) {
        task.suspended = false;
        if (payload.state) task.state = payload.state;
        if (payload.cable) task.cable = payload.cable;
        announce(district);
        if (window.TeskilatPool) window.TeskilatPool.resume(district.slug, task.id, task.title, task.state, task.cable, district.name, district.monogram);
        renderLive(district);
    }

    function applyDelete(district, task) {
        district.live = (district.live || []).filter(function (item) { return item.id !== task.id; });
        announce(district);
        if (window.TeskilatPool) window.TeskilatPool.drop(district.slug, task.id);
        if (!district.live.length) {
            close();
            return;
        }
        district.selectedId = district.live[0].id;
        renderLive(district);
    }

    function postArchive(act) {
        if (sending || mode !== "thread" || !current || !archiveRow) return;
        var row = archiveRow;
        var district = current;
        var params = new URLSearchParams();
        params.set("__RequestVerificationToken", tokenValue());
        params.set("yanit", "json");
        sending = true;
        fetch("/teskilat-alani/ilce/" + encodeURIComponent(district.slug) + "/gorev/" + row.id + "/" + act, {
            method: "POST",
            headers: {
                "Content-Type": "application/x-www-form-urlencoded;charset=UTF-8",
                "Accept": "application/json"
            },
            body: params.toString()
        }).then(function (response) {
            return response.json();
        }).then(function (payload) {
            sending = false;
            if (!payload || !payload.ok) {
                showError(payload && payload.error ? payload.error : "");
                return;
            }
            showError("");
            if (act === "arsiv-devam") applyRestore(district, row, payload);
            else if (act === "arsiv-sil") applyArchiveDelete(district, row);
        }).catch(function () {
            sending = false;
        });
    }

    function applyRestore(district, row, payload) {
        district.archive = (district.archive || []).filter(function (item) { return item.id !== row.id; });
        district.live = district.live || [];
        district.live.unshift({
            id: row.id,
            title: row.title,
            state: payload.state || "Verildi",
            cable: payload.cable || "verildi",
            suspended: false,
            given: row.given || "",
            due: row.due || "",
            late: !!row.late,
            messages: row.messages || []
        });
        archiveRow = null;
        announce(district);
        shiftArchive(district.slug, -1);
        if (window.TeskilatPool) {
            window.TeskilatPool.resume(district.slug, row.id, row.title, payload.state, payload.cable, district.name, district.monogram);
        }
        renderArchiveList(district);
    }

    function applyArchiveDelete(district, row) {
        district.archive = (district.archive || []).filter(function (item) { return item.id !== row.id; });
        announce(district);
        archiveRow = null;
        shiftArchive(district.slug, -1);
        renderArchiveList(district);
    }

    function stopVoiceUi() {
        recording = false;
        if (!voiceBtn) return;
        voiceBtn.classList.remove("is-recording");
        voiceBtn.setAttribute("aria-pressed", "false");
    }

    if (form) {
        form.addEventListener("submit", function (event) {
            event.preventDefault();
            postMessage(null, null);
        });
    }
    if (actionsEl) {
        actionsEl.addEventListener("click", function (event) {
            var button = event.target.closest("[data-act]");
            if (!button || button.hidden) return;
            var act = button.getAttribute("data-act");
            if (act === "bitir") {
                askConfirm(act, "Bu görev bitirilsin ve arşive kaydedilsin mi?", "Bitir");
                return;
            }
            if (act === "sil") {
                askConfirm(act, "Bu görev silinsin mi?", "Sil");
                return;
            }
            if (act === "arsiv-sil") {
                askConfirm(act, "Bu arşiv görevi silinsin mi?", "Sil");
                return;
            }
            if (act === "arsiv-devam" || act === "arsiv-sil") {
                postArchive(act);
                return;
            }
            postAction(act);
        });
    }
    if (fileBtn && fileInput) {
        fileBtn.addEventListener("click", function () {
            if (recording || sending || mode !== "live") return;
            fileInput.click();
        });
        fileInput.addEventListener("change", function () {
            var file = fileInput.files && fileInput.files[0];
            if (!file) return;
            postMessage(file, "dosya");
        });
    }
    if (voiceBtn) {
        voiceBtn.addEventListener("click", function () {
            if (sending || mode !== "live") return;
            if (recording && recorder && recorder.state === "recording") {
                discardVoice = false;
                recorder.stop();
                return;
            }
            if (!navigator.mediaDevices || !navigator.mediaDevices.getUserMedia || typeof MediaRecorder === "undefined") {
                showError("Ses kaydı bu tarayıcıda açılamadı.");
                return;
            }
            navigator.mediaDevices.getUserMedia({ audio: true }).then(function (mic) {
                var chunks = [];
                var options = {};
                if (MediaRecorder.isTypeSupported && MediaRecorder.isTypeSupported("audio/webm")) options.mimeType = "audio/webm";
                recorder = options.mimeType ? new MediaRecorder(mic, options) : new MediaRecorder(mic);
                recorder.addEventListener("dataavailable", function (event) {
                    if (event.data && event.data.size) chunks.push(event.data);
                });
                recorder.addEventListener("stop", function () {
                    mic.getTracks().forEach(function (track) { track.stop(); });
                    var dropped = discardVoice;
                    discardVoice = false;
                    stopVoiceUi();
                    if (dropped || !chunks.length) return;
                    var type = recorder.mimeType || "audio/webm";
                    var ext = "webm";
                    if (type.indexOf("mp4") >= 0) ext = "m4a";
                    else if (type.indexOf("ogg") >= 0) ext = "ogg";
                    postMessage(new File([new Blob(chunks, { type: type })], "ses." + ext, { type: type }), "ses");
                });
                discardVoice = false;
                recorder.start();
                recording = true;
                voiceBtn.classList.add("is-recording");
                voiceBtn.setAttribute("aria-pressed", "true");
                showError("");
            }).catch(function () {
                showError("Ses kaydı açılamadı.");
            });
        });
    }

    function preferConnected(district) {
        var chosen = null;
        (district.live || []).forEach(function (task) {
            if (!chosen && task.id === district.selectedId && !task.suspended) chosen = task;
        });
        if (!chosen) {
            (district.live || []).forEach(function (task) {
                if (!chosen && !task.suspended) chosen = task;
            });
        }
        if (chosen) district.selectedId = chosen.id;
    }

    window.TeskilatMerkez = {
        openLive: function (slug, taskId) {
            var district = bySlug[slug];
            if (!district) return;
            if (taskId) district.selectedId = Number(taskId);
            else preferConnected(district);
            open(slug, true);
        },
        openArchive: function (slug) { open(slug, false); },
        openFinished: function (slug, taskId) {
            var district = bySlug[slug];
            if (!district) return;
            var wanted = Number(taskId);
            var row = null;
            (district.archive || []).forEach(function (item) {
                if (item.id === wanted) row = item;
            });
            if (!row) return;
            lastFocus = document.activeElement;
            root.hidden = false;
            lock(true);
            renderArchiveThread(district, row);
            if (backEl) backEl.hidden = true;
            if (closeEl) closeEl.focus();
        }
    };
})();
