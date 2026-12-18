(function () {
    var dialog = document.getElementById("arsiv-modal");
    var list = document.getElementById("arsiv-list");
    var thread = document.getElementById("arsiv-thread");
    var title = document.getElementById("arsiv-modal-title");
    var count = document.getElementById("arsiv-modal-count");
    var threadTitle = document.getElementById("arsiv-thread-title");
    var threadBody = document.getElementById("arsiv-thread-body");
    var back = document.getElementById("arsiv-back");
    var find = document.getElementById("arsiv-find");
    var queryBox = document.getElementById("arsiv-ara");
    var fromBox = document.getElementById("arsiv-bas");
    var toBox = document.getElementById("arsiv-bit");
    var clearBtn = document.getElementById("arsiv-ara-clear");
    var resetBtn = document.getElementById("arsiv-find-reset");
    var miss = document.getElementById("arsiv-find-empty");
    var onay = document.getElementById("arsiv-onay");
    var onayName = document.getElementById("arsiv-onay-name");
    var onayError = document.getElementById("arsiv-onay-error");
    var pendingDelete = null;
    if (!dialog || !list || !thread || !title || !count || !threadTitle || !threadBody || !back) return;

    var sections = list.querySelectorAll("[data-district]");

    function sectionFor(name) {
        var found = null;
        sections.forEach(function (node) {
            var match = node.getAttribute("data-district") === name;
            node.hidden = !match;
            if (match) found = node;
        });
        return found;
    }

    function showList() {
        dialog.classList.remove("is-thread");
        thread.hidden = true;
        list.hidden = false;
        var close = dialog.querySelector(".arsiv-modal__close");
        if (close) close.focus();
    }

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

    function openSection() {
        return list.querySelector("[data-district]:not([hidden])");
    }

    function paintCount() {
        var section = openSection();
        var rows = section ? section.querySelectorAll(".arsiv-row") : [];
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
        if (total === 0) count.textContent = "Arşivlenen görev yok";
        else if (shown === 0) count.textContent = "Eşleşen görev yok";
        else if (shown === 1) count.textContent = "1 arşivlenen görev";
        else count.textContent = shown + " arşivlenen görev";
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

    document.querySelectorAll(".arsiv-box").forEach(function (box) {
        box.addEventListener("click", function () {
            var name = box.getAttribute("data-district") || "";
            title.textContent = name + " — Tamamlanan Görev Arşivi";
            sectionFor(name);
            if (queryBox) queryBox.value = "";
            if (fromBox) fromBox.value = "";
            if (toBox) toBox.value = "";
            paintCount();
            dialog.classList.remove("is-thread");
            thread.hidden = true;
            list.hidden = false;
            if (typeof dialog.showModal === "function" && !dialog.open) dialog.showModal();
        });
    });

    if (find) {
        find.addEventListener("submit", function (event) { event.preventDefault(); });
        find.addEventListener("input", paintCount);
        find.querySelectorAll("[data-range]").forEach(function (button) {
            button.addEventListener("click", function () {
                var span = preset(button.getAttribute("data-range"));
                if (fromBox) fromBox.value = span.from;
                if (toBox) toBox.value = span.to;
                paintCount();
            });
        });
    }
    if (clearBtn && queryBox) {
        clearBtn.addEventListener("click", function () {
            queryBox.value = "";
            queryBox.focus();
            paintCount();
        });
    }
    if (resetBtn) {
        resetBtn.addEventListener("click", function () {
            if (queryBox) queryBox.value = "";
            if (fromBox) fromBox.value = "";
            if (toBox) toBox.value = "";
            paintCount();
        });
    }

    function askDelete(button, error) {
        if (!onay) return;
        pendingDelete = button;
        var row = button.closest(".arsiv-row");
        if (onayName) onayName.textContent = row ? (row.getAttribute("data-title") || "") : "";
        if (onayError) {
            onayError.hidden = !error;
            onayError.textContent = error || "";
        }
        onay.returnValue = "";
        onay.showModal();
    }

    if (onay) {
        onay.addEventListener("close", function () {
            var button = pendingDelete;
            var act = onay.returnValue;
            pendingDelete = null;
            if (act !== "delete" || !button) return;
            erase(button);
        });
    }

    list.addEventListener("click", function (event) {
        var ask = event.target.closest(".arsiv-drop");
        if (ask) {
            askDelete(ask);
            return;
        }
        var paper = event.target.closest("a.arsiv-paper");
        if (!paper || paper.target === "_blank") return;
        if (event.metaKey || event.ctrlKey || event.shiftKey || event.altKey || event.button !== 0) return;
        event.preventDefault();
        openThread(paper.getAttribute("href") || "", paper.querySelector(".arsiv-paper__title"));
    });

    async function erase(button) {
        var slug = button.getAttribute("data-slug") || "";
        var id = button.getAttribute("data-task") || "";
        var token = find ? find.querySelector("input[name='__RequestVerificationToken']") : null;
        var params = new URLSearchParams();
        params.set("__RequestVerificationToken", token ? token.value : "");
        params.set("yanit", "json");
        button.disabled = true;
        try {
            var response = await fetch("/teskilat-alani/ilce/" + encodeURIComponent(slug) + "/gorev/" + encodeURIComponent(id) + "/arsiv-sil", {
                method: "POST",
                headers: {
                    "Content-Type": "application/x-www-form-urlencoded;charset=UTF-8",
                    "Accept": "application/json"
                },
                body: params.toString()
            });
            var payload = await response.json();
            if (!payload || !payload.ok) {
                button.disabled = false;
                askDelete(button, payload && payload.error ? payload.error : "Silinemedi");
                return;
            }
            var row = button.closest(".arsiv-row");
            if (row) row.remove();
            paintCount();
        } catch (error) {
            button.disabled = false;
            askDelete(button, "Silinemedi");
        }
    }

    back.addEventListener("click", showList);

    dialog.addEventListener("close", function () {
        dialog.classList.remove("is-thread");
        thread.hidden = true;
        list.hidden = false;
        threadBody.replaceChildren();
    });

    async function openThread(href, heading) {
        list.hidden = true;
        thread.hidden = false;
        dialog.classList.add("is-thread");
        threadTitle.textContent = heading ? heading.textContent : "";
        threadBody.textContent = "Yazışma açılıyor…";
        back.focus();
        try {
            var response = await fetch(href, { headers: { "Accept": "text/html" } });
            if (!response.ok) throw new Error("status");
            var html = await response.text();
            var doc = new DOMParser().parseFromString(html, "text/html");
            var lines = doc.querySelector(".teskilat-district__lines");
            threadBody.replaceChildren();
            if (lines) {
                threadBody.append(lines);
                return;
            }
            var note = document.createElement("p");
            note.className = "arsiv-empty";
            note.textContent = "Bu görevde ileti yok.";
            threadBody.append(note);
        } catch (error) {
            threadBody.textContent = "Yazışma açılamadı.";
        }
    }

    if (!("closedBy" in HTMLDialogElement.prototype)) {
        var outside = function (event) {
            var rect = dialog.getBoundingClientRect();
            return event.clientX < rect.left || event.clientX > rect.right || event.clientY < rect.top || event.clientY > rect.bottom;
        };
        var pressedOutside = false;
        dialog.addEventListener("pointerdown", function (event) { pressedOutside = outside(event); });
        dialog.addEventListener("pointerup", function (event) {
            if (pressedOutside && outside(event)) dialog.close();
        });
    }
})();
