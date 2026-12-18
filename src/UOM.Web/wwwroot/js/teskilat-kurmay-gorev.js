(function () {
    if (!document.body.classList.contains("kd-gorev")) return;

    var title = document.getElementById("title");
    var body = document.getElementById("body");
    var due = document.getElementById("due");
    var headTitle = document.getElementById("kd-onizleme-baslik");
    var dueOut = document.querySelectorAll("[data-kd-due]");
    var counter = document.getElementById("kd-sayac");
    var chips = Array.prototype.slice.call(document.querySelectorAll("[data-days]"));

    function paintTitle() {
        if (!title || !headTitle) return;
        var value = title.value.trim();
        headTitle.textContent = value || "Başlık";
        headTitle.classList.toggle("is-empty", !value);
    }

    function paintDue() {
        if (!due) return;
        var text = "—";
        var parts = (due.value || "").split("-");
        if (parts.length === 3) text = parts[2] + "." + parts[1] + "." + parts[0];
        dueOut.forEach(function (node) { node.textContent = text; });
    }

    function paintCount() {
        if (!body || !counter) return;
        var max = Number(body.getAttribute("maxlength") || "2000");
        counter.textContent = body.value.length + " / " + max;
        counter.classList.toggle("is-near", body.value.length > max * 0.9);
    }

    if (title) title.addEventListener("input", paintTitle);
    if (body) {
        body.addEventListener("input", paintCount);
        document.querySelectorAll("[data-wrap]").forEach(function (button) {
            button.addEventListener("click", function () { setTimeout(paintCount, 0); });
        });
    }
    if (due) {
        due.addEventListener("input", function () {
            chips.forEach(function (chip) { chip.setAttribute("aria-pressed", "false"); });
            paintDue();
        });
        due.addEventListener("change", paintDue);
    }

    chips.forEach(function (chip) {
        chip.addEventListener("click", function () {
            chips.forEach(function (item) { item.setAttribute("aria-pressed", item === chip ? "true" : "false"); });
            setTimeout(paintDue, 0);
        });
    });

    paintTitle();
    paintDue();
    paintCount();
})();
