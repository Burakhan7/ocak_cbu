(function () {
    var filterButtons = Array.prototype.slice.call(document.querySelectorAll("[data-ilce-filter]"));
    var districtCards = Array.prototype.slice.call(document.querySelectorAll(".teskilat-board__catalog .teskilat-board__district"));
    filterButtons.forEach(function (button) {
        button.addEventListener("click", function () {
            var mode = button.getAttribute("data-ilce-filter") || "all";
            filterButtons.forEach(function (item) {
                item.setAttribute("aria-pressed", item === button ? "true" : "false");
            });
            districtCards.forEach(function (card) {
                var busy = card.getAttribute("data-busy") === "1";
                card.hidden = (mode === "busy" && !busy) || (mode === "idle" && busy);
            });
        });
    });
    districtCards.forEach(function (card) {
        if (card.getAttribute("data-busy") !== "1") return;
        card.tabIndex = 0;
        function openChat() {
            if (!window.TeskilatMerkez || !window.TeskilatMerkez.openLive) return;
            window.TeskilatMerkez.openLive((card.id || "").replace(/^ilce-/, ""));
        }
        card.addEventListener("click", function (event) {
            if (event.target.closest(".teskilat-board__menu, a, button")) return;
            openChat();
        });
        card.addEventListener("keydown", function (event) {
            if (event.target !== card) return;
            if (event.key !== "Enter" && event.key !== " ") return;
            event.preventDefault();
            openChat();
        });
    });
    var boardDialog = document.getElementById("teskilat-dialog");
    if (boardDialog && window.MutationObserver) {
        new MutationObserver(function () {
            if (!boardDialog.hidden) return;
            var active = document.activeElement;
            if (active && active.classList && active.classList.contains("teskilat-board__district")) active.blur();
        }).observe(boardDialog, { attributes: true, attributeFilter: ["hidden"] });
    }
    document.querySelectorAll(".pano-alert__close").forEach(function (button) {
        button.addEventListener("click", function () {
            var alert = button.closest(".teskilat-board__alert");
            if (alert) alert.hidden = true;
        });
    });

    var box = document.getElementById("pano-switch");
    var due = document.getElementById("pano-due");
    var raw = document.getElementById("teskilat-dialog-data");
    if (!box || !due || !raw || !window.TeskilatMerkez) return;

    var districts = [];
    try {
        districts = JSON.parse(raw.textContent);
    } catch (error) {
        districts = [];
    }

    var current = null;
    var pending = {};

    function bothSides(task) {
        var own = false;
        var theirs = false;
        (task.messages || []).forEach(function (line) {
            if (line.own) own = true;
            else theirs = true;
        });
        return own && theirs;
    }

    function paint(task) {
        task.cable = "suruyor";
        task.state = "Sürüyor";
        if (window.TeskilatPool && window.TeskilatPool.setKind) window.TeskilatPool.setKind(task.id, "suruyor");
        var dialog = document.getElementById("teskilat-dialog");
        var state = document.getElementById("teskilat-dialog-state");
        if (!dialog || dialog.hidden || !state) return;
        var title = task.title || "";
        if (state.textContent.indexOf(title) !== 0) return;
        state.textContent = title + " · Sürüyor";
        state.className = "teskilat-dialog__state teskilat-dialog__state--suruyor";
    }

    function note(task) {
        if (!task || task.suspended || task.cable === "suruyor" || task.cable === "bitti") return;
        if (!bothSides(task)) return;
        if (pending[task.id] === "done") {
            paint(task);
            return;
        }
        if (pending[task.id] === "send") return;
        var tokenInput = document.querySelector("#teskilat-dialog-composer input[name='__RequestVerificationToken']");
        var body = new URLSearchParams();
        body.set("__RequestVerificationToken", tokenInput ? tokenInput.value : "");
        body.set("progress", "Sürüyor");
        pending[task.id] = "send";
        fetch("/teskilat-alani/gorevler/" + task.id + "/ilerleme", {
            method: "POST",
            redirect: "manual",
            headers: { "Content-Type": "application/x-www-form-urlencoded;charset=UTF-8" },
            body: body.toString()
        }).then(function (response) {
            var ok = response.type === "opaqueredirect" || (response.status >= 300 && response.status < 400);
            if (!ok) {
                delete pending[task.id];
                return;
            }
            pending[task.id] = "done";
            paint(task);
        }).catch(function () {
            delete pending[task.id];
        });
    }

    function districtOf(slug) {
        var found = null;
        districts.forEach(function (item) {
            if (item.slug === slug) found = item;
        });
        return found;
    }

    function taskOf(district, taskId) {
        var found = null;
        (district.live || []).forEach(function (item) {
            if (taskId && item.id === Number(taskId)) found = item;
            else if (!taskId && !found && !item.suspended) found = item;
        });
        return found;
    }

    function show(slug, taskId) {
        var district = districtOf(slug);
        var task = district ? taskOf(district, taskId) : null;
        current = district && task ? { district: district, task: task } : null;
        if (!current || current.task.suspended) {
            box.hidden = true;
            return;
        }
        box.hidden = false;
        due.textContent = current.task.due ? "Son tarih: " + current.task.due : "Son tarih yok";
    }

    window.TeskilatPano = { note: note };

    var openLive = window.TeskilatMerkez.openLive;
    window.TeskilatMerkez.openLive = function (slug, taskId) {
        openLive(slug, taskId);
        show(slug, taskId);
    };

    document.addEventListener("teskilat:tasks", function (event) {
        var district = event.detail && event.detail.district;
        if (!district) return;
        (district.live || []).forEach(note);
    });

    districts.forEach(function (district) {
        (district.live || []).forEach(note);
    });

    var close = document.getElementById("teskilat-dialog-close");
    if (close) close.addEventListener("click", function () { box.hidden = true; });
})();
