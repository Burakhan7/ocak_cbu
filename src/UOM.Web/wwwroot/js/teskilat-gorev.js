(function () {
    var form = document.querySelector(".gorev-sheet");
    var hint = document.getElementById("ilce-yardim");
    var submit = document.getElementById("gorev-ver");
    var due = document.getElementById("due");

    function boxes() {
        return form ? Array.prototype.slice.call(form.querySelectorAll("input[name='assigneeId']")) : [];
    }

    function paintCount() {
        var count = boxes().filter(function (box) { return box.checked; }).length;
        var text = count === 1 ? "1 ilçe seçildi" : count + " ilçe seçildi";
        if (hint) hint.textContent = text;
        if (submit) submit.textContent = count > 0 ? "Görevi ver · " + count + " ilçe" : "Görevi ver";
    }

    if (form) {
        form.addEventListener("change", function (event) {
            if (event.target && event.target.name === "assigneeId") paintCount();
        });
        form.addEventListener("click", function (event) {
            var pick = event.target.closest("[data-pick]");
            if (pick) {
                var on = pick.getAttribute("data-pick") === "all";
                boxes().forEach(function (box) { box.checked = on; });
                paintCount();
                return;
            }
            var days = event.target.closest("[data-days]");
            if (!days || !due) return;
            var next = new Date();
            next.setDate(next.getDate() + Number(days.getAttribute("data-days") || "0"));
            var month = String(next.getMonth() + 1).padStart(2, "0");
            var day = String(next.getDate()).padStart(2, "0");
            due.value = next.getFullYear() + "-" + month + "-" + day;
        });
    }

    var buttons = Array.prototype.slice.call(document.querySelectorAll("[data-gorev-filter]"));
    var rows = Array.prototype.slice.call(document.querySelectorAll(".gorev-row"));
    var search = document.getElementById("gorev-ara");
    var district = document.getElementById("gorev-ilce");
    var filter = "tumu";

    function apply() {
        var query = search ? search.value.trim().toLocaleLowerCase("tr") : "";
        var name = district ? district.value : "";
        rows.forEach(function (row) {
            var progress = row.getAttribute("data-progress") || "";
            var late = row.getAttribute("data-late") === "1";
            var status = filter === "tumu"
                || (filter === "gecikti" && late)
                || progress === filter;
            var heading = row.querySelector(".gorev-row__title");
            var haystack = ((heading ? heading.textContent : "") + " " + (row.getAttribute("data-note") || "")).toLocaleLowerCase("tr");
            var titled = !query || haystack.indexOf(query) !== -1;
            var local = !name || row.getAttribute("data-district") === name;
            row.hidden = !(status && titled && local);
        });
        var done = document.querySelector(".gorev-done");
        if (done && filter !== "tumu" && filter !== "bitti") {
            var any = done.querySelector(".gorev-row:not([hidden])");
            done.open = !!any;
        }
    }

    buttons.forEach(function (button) {
        button.addEventListener("click", function () {
            filter = button.getAttribute("data-gorev-filter") || "tumu";
            buttons.forEach(function (item) {
                item.setAttribute("aria-pressed", item === button ? "true" : "false");
            });
            apply();
        });
    });
    if (search) search.addEventListener("input", apply);
    if (district) district.addEventListener("change", apply);

    var saved = document.querySelector(".gorev-row.is-saved");
    if (saved && saved.scrollIntoView) saved.scrollIntoView({ block: "center" });
})();
