(function () {
    var title = document.getElementById("title");
    var body = document.getElementById("body");
    var due = document.getElementById("due");
    var preview = document.getElementById("yeni-onizleme");
    var file = document.getElementById("gorsel");
    var shots = document.getElementById("gorsel-onizleme");
    var strong = preview ? preview.querySelector("strong") : null;

    function stamp(days) {
        var next = new Date();
        if (days === "week") {
            var shift = (7 - next.getDay()) % 7;
            next.setDate(next.getDate() + shift);
        } else {
            next.setDate(next.getDate() + Number(days || "0"));
        }
        var month = String(next.getMonth() + 1).padStart(2, "0");
        var day = String(next.getDate()).padStart(2, "0");
        if (due) due.value = next.getFullYear() + "-" + month + "-" + day;
    }

    if (title && strong) {
        title.addEventListener("input", function () {
            strong.textContent = title.value.trim() || "Başlık";
        });
    }

    document.querySelectorAll("[data-days]").forEach(function (button) {
        button.addEventListener("click", function () {
            stamp(button.getAttribute("data-days"));
        });
    });

    document.querySelectorAll("[data-wrap]").forEach(function (button) {
        button.addEventListener("click", function () {
            if (!body) return;
            var mark = button.getAttribute("data-wrap") || "";
            var start = body.selectionStart || 0;
            var end = body.selectionEnd || 0;
            var selected = body.value.slice(start, end) || "metin";
            var next = body.value.slice(0, start) + mark + selected + mark + body.value.slice(end);
            body.value = next;
            body.focus();
        });
    });

    function paintFile() {
        if (!shots) return;
        while (shots.firstChild) shots.removeChild(shots.firstChild);
        var picked = file && file.files && file.files[0];
        if (!picked) return;
        var figure = document.createElement("figure");
        var img = document.createElement("img");
        img.alt = picked.name;
        img.src = URL.createObjectURL(picked);
        var caption = document.createElement("figcaption");
        caption.textContent = picked.name;
        var remove = document.createElement("button");
        remove.type = "button";
        remove.textContent = "Kaldır";
        remove.addEventListener("click", function () {
            if (file) file.value = "";
            paintFile();
        });
        figure.appendChild(img);
        figure.appendChild(caption);
        figure.appendChild(remove);
        shots.appendChild(figure);
    }

    if (file) file.addEventListener("change", paintFile);
})();
