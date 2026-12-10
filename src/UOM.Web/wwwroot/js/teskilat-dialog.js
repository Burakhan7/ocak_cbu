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
    var mode = "";
    var current = null;
    var sending = false;
    var lastFocus = null;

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
        lines.forEach(function (line) {
            var item = document.createElement("li");
            item.className = "teskilat-dialog__bubble " + (line.own ? "teskilat-dialog__bubble--own" : "teskilat-dialog__bubble--theirs");
            var text = document.createElement("p");
            text.textContent = line.body || "";
            var time = document.createElement("time");
            time.textContent = line.time || "";
            if (line.at) time.dateTime = line.at;
            item.appendChild(text);
            item.appendChild(time);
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
        if (input) input.focus();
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

    function close() {
        root.hidden = true;
        lock(false);
        mode = "";
        current = null;
        sending = false;
        showError("");
        if (input) input.value = "";
        if (lastFocus && lastFocus.focus) lastFocus.focus();
    }

    document.querySelectorAll(".teskilat-board__district-link").forEach(function (link) {
        link.addEventListener("click", function (event) {
            if (event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
            if (event.button !== undefined && event.button !== 0) return;
            event.preventDefault();
            open(link.getAttribute("data-slug"), false);
        });
    });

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
        if (event.key === "Escape" && !root.hidden) close();
    });
    if (form) {
        form.addEventListener("submit", function (event) {
            event.preventDefault();
            if (sending || mode !== "live" || !current) return;
            var task = selectedLive(current);
            if (!task) return;
            var tokenInput = document.querySelector("input[name='__RequestVerificationToken']");
            var params = new URLSearchParams();
            params.set("__RequestVerificationToken", tokenInput ? tokenInput.value : "");
            params.set("body", input ? input.value : "");
            params.set("yanit", "json");
            sending = true;
            fetch("/teskilat-alani/ilce/" + encodeURIComponent(current.slug) + "/gorev/" + task.id, {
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
                if (input) input.value = "";
                task.messages = task.messages || [];
                task.messages.push({
                    sender: payload.sender,
                    body: payload.body,
                    time: payload.time,
                    at: payload.at,
                    own: true
                });
                renderMessages(task.messages, "Bu görevde ileti yok.");
            }).catch(function () {
                sending = false;
            });
        });
    }

    window.TeskilatMerkez = {
        openLive: function (slug) { open(slug, true); },
        openArchive: function (slug) { open(slug, false); }
    };
})();
