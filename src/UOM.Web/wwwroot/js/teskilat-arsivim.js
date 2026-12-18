(function () {
    var slug = document.body.getAttribute("data-slug") || "";
    var list = document.getElementById("arsiv-list");
    var find = document.getElementById("arsiv-find");
    var queryBox = document.getElementById("arsiv-ara");
    var fromBox = document.getElementById("arsiv-bas");
    var toBox = document.getElementById("arsiv-bit");
    var clearBtn = document.getElementById("arsiv-ara-clear");
    var resetBtn = document.getElementById("arsiv-find-reset");
    var miss = document.getElementById("arsiv-find-empty");
    var count = document.getElementById("arsiv-sayac");
    if (!list) return;

    function stamp(text) {
        var parts = String(text || "").split(".");
        if (parts.length !== 3 || parts[0].length === 0) return "";
        var day = parts[0].padStart(2, "0");
        var month = parts[1].padStart(2, "0");
        return parts[2] + "-" + month + "-" + day;
    }

    function rowMatches(row, query, from, to) {
        var name = (row.getAttribute("data-title") || "").toLocaleLowerCase("tr");
        if (query && name.indexOf(query) === -1) return false;
        var start = stamp(row.getAttribute("data-start"));
        var end = stamp(row.getAttribute("data-end")) || start;
        if ((from || to) && !start) return false;
        if (from && end && end < from) return false;
        if (to && start && start > to) return false;
        return true;
    }

    function dayStamp(date) {
        var month = String(date.getMonth() + 1).padStart(2, "0");
        var day = String(date.getDate()).padStart(2, "0");
        return date.getFullYear() + "-" + month + "-" + day;
    }

    function preset(kind) {
        var now = new Date();
        if (kind === "7") {
            return {
                from: dayStamp(new Date(now.getFullYear(), now.getMonth(), now.getDate() - 6)),
                to: dayStamp(now)
            };
        }
        if (kind === "month") {
            return {
                from: dayStamp(new Date(now.getFullYear(), now.getMonth(), 1)),
                to: dayStamp(new Date(now.getFullYear(), now.getMonth() + 1, 0))
            };
        }
        return { from: "", to: "" };
    }

    function paint() {
        var rows = list.querySelectorAll(".arsiv-row");
        var query = queryBox ? queryBox.value.trim().toLocaleLowerCase("tr") : "";
        var from = fromBox ? fromBox.value : "";
        var to = toBox ? toBox.value : "";
        var total = 0;
        var shown = 0;
        Array.prototype.forEach.call(rows, function (row) {
            total += 1;
            var ok = rowMatches(row, query, from, to);
            row.hidden = !ok;
            if (ok) shown += 1;
        });
        if (miss) miss.hidden = !(total > 0 && shown === 0);
        if (count) {
            if (total === 0) count.textContent = "Arşivlenen görev yok";
            else if (shown === 0) count.textContent = "Eşleşen görev yok";
            else if (shown === 1) count.textContent = "1 arşivlenen görev";
            else count.textContent = shown + " arşivlenen görev";
        }
        var typed = !!(queryBox && queryBox.value.trim());
        if (clearBtn) clearBtn.hidden = !typed;
        if (resetBtn) resetBtn.hidden = !(typed || from || to);
        if (find) {
            find.querySelectorAll("[data-range]").forEach(function (button) {
                var span = preset(button.getAttribute("data-range"));
                button.setAttribute("aria-pressed", span.from === from && span.to === to ? "true" : "false");
            });
        }
    }

    list.querySelectorAll(".arsiv-paper").forEach(function (paper) {
        paper.addEventListener("click", function () {
            if (!window.TeskilatMerkez || !window.TeskilatMerkez.openFinished) return;
            window.TeskilatMerkez.openFinished(slug, paper.getAttribute("data-task"));
        });
    });

    if (find) {
        find.addEventListener("submit", function (event) { event.preventDefault(); });
        find.addEventListener("input", paint);
        find.querySelectorAll("[data-range]").forEach(function (button) {
            button.addEventListener("click", function () {
                var span = preset(button.getAttribute("data-range"));
                if (fromBox) fromBox.value = span.from;
                if (toBox) toBox.value = span.to;
                paint();
            });
        });
    }
    if (clearBtn && queryBox) {
        clearBtn.addEventListener("click", function () {
            queryBox.value = "";
            queryBox.focus();
            paint();
        });
    }
    if (resetBtn) {
        resetBtn.addEventListener("click", function () {
            if (queryBox) queryBox.value = "";
            if (fromBox) fromBox.value = "";
            if (toBox) toBox.value = "";
            paint();
        });
    }
    paint();
})();
