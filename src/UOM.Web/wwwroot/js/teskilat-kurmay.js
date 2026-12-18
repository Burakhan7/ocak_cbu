(function () {
    var body = document.body;
    if (!body || !body.classList.contains("kd")) return;

    var wide = window.matchMedia("(min-width: 1100px)");
    var rows = Array.prototype.slice.call(document.querySelectorAll("[data-kd-row]"));
    var tabs = Array.prototype.slice.call(document.querySelectorAll("[data-kd-tab]"));
    var groups = Array.prototype.slice.call(document.querySelectorAll("[data-kd-group]"));
    var search = document.getElementById("kd-ara");
    var tab = "all";
    var query = "";

    function norm(text) {
        return (text || "").toLocaleLowerCase("tr-TR");
    }

    function matchTab(row) {
        if (tab === "all") return true;
        if (tab === "late") return row.getAttribute("data-late") === "1";
        return row.getAttribute("data-state") === tab;
    }

    function apply() {
        rows.forEach(function (row) {
            var hay = norm(row.getAttribute("data-search") || row.textContent);
            row.hidden = !(matchTab(row) && (!query || hay.indexOf(query) !== -1));
        });
        groups.forEach(function (group) {
            var key = group.getAttribute("data-kd-group");
            var visible = rows.filter(function (row) {
                return row.getAttribute("data-state") === key && !row.hidden;
            }).length;
            group.hidden = visible === 0;
            var count = group.querySelector("[data-kd-group-count]");
            if (count) count.textContent = String(visible);
        });
        tabs.forEach(function (button) {
            var key = button.getAttribute("data-kd-tab");
            var count = button.querySelector("[data-kd-tab-count]");
            if (!count) return;
            count.textContent = String(rows.filter(function (row) {
                if (key === "all") return true;
                if (key === "late") return row.getAttribute("data-late") === "1";
                return row.getAttribute("data-state") === key;
            }).length);
        });
        var empty = document.getElementById("kd-empty");
        if (empty) empty.hidden = rows.some(function (row) { return !row.hidden; });
    }

    tabs.forEach(function (button) {
        button.addEventListener("click", function () {
            tab = button.getAttribute("data-kd-tab") || "all";
            tabs.forEach(function (item) {
                item.setAttribute("aria-selected", item === button ? "true" : "false");
            });
            apply();
        });
    });

    if (search) {
        search.addEventListener("input", function () {
            query = norm(search.value.trim());
            apply();
        });
    }

    document.addEventListener("keydown", function (event) {
        if ((event.ctrlKey || event.metaKey) && (event.key === "k" || event.key === "K")) {
            if (!search) return;
            event.preventDefault();
            search.focus();
            search.select();
        }
    });

    function select(row) {
        rows.forEach(function (item) {
            if (item === row) item.setAttribute("aria-current", "true");
            else item.removeAttribute("aria-current");
        });
    }

    function open(row) {
        select(row);
        var slug = row.getAttribute("data-slug");
        var id = row.getAttribute("data-task-id");
        if (slug && window.TeskilatMerkez && window.TeskilatMerkez.openLive) {
            window.TeskilatMerkez.openLive(slug, id);
        }
        var frame = document.querySelector("#teskilat-dialog .teskilat-dialog__frame");
        if (frame) frame.setAttribute("aria-modal", wide.matches ? "false" : "true");
    }

    rows.forEach(function (row) {
        if (!row.hasAttribute("data-slug")) return; // ilçe hesabında teskilat-ilce.js açar
        row.addEventListener("click", function () { open(row); });
    });
    rows.forEach(function (row) {
        if (row.hasAttribute("data-slug")) return;
        row.addEventListener("click", function () { select(row); });
    });

    var dialog = document.getElementById("teskilat-dialog");
    if (dialog && window.MutationObserver) {
        new MutationObserver(function () {
            if (dialog.hidden) select(null);
        }).observe(dialog, { attributes: true, attributeFilter: ["hidden"] });
    }

    // teskilat-pool.js bu sayfada çalışmıyor (kablo tahtası yok). teskilat-dialog.js
    // bitir / askıya al / devam / sil sonrası window.TeskilatPool çağırıyor; listeyi güncelleyen küçük bir karşılık.
    function rowOf(taskId) {
        var found = null;
        rows.forEach(function (row) {
            if (row.getAttribute("data-task-id") === String(taskId)) found = row;
        });
        return found;
    }

    function setState(row, state) {
        if (!row) return;
        row.setAttribute("data-state", state);
        var dot = row.querySelector(".kd-dot");
        if (dot && row.getAttribute("data-late") !== "1") dot.className = "kd-dot kd-dot--" + state;
        var group = document.querySelector("[data-kd-list='" + state + "']");
        if (group) group.appendChild(row);
        apply();
    }

    if (!window.TeskilatPool) {
        window.TeskilatPool = {
            setKind: function (taskId, kind) { setState(rowOf(taskId), kind === "suruyor" ? "suruyor" : "verildi"); },
            drop: function (slug, taskId) {
                var row = rowOf(taskId);
                if (row) {
                    rows.splice(rows.indexOf(row), 1);
                    row.remove();
                }
                apply();
            },
            detach: function (slug, taskId) { this.drop(slug, taskId); },
            suspend: function (slug, taskId) { setState(rowOf(taskId), "askida"); },
            resume: function (slug, taskId, title, state, cable) { setState(rowOf(taskId), cable === "suruyor" ? "suruyor" : "verildi"); },
            attach: function () {}
        };
    }

    apply();

    // Geniş ekranda ilk görev sağ panelde açık gelsin (taslaktaki gibi)
    if (wide.matches) {
        var first = rows.filter(function (row) { return !row.hidden && row.hasAttribute("data-slug"); })[0];
        if (first) open(first);
    }
})();
