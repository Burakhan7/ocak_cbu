(function () {
    var returning = document.querySelector("dialog[data-return]");
    if (returning && typeof returning.showModal === "function") returning.showModal();

    if (!("commandForElement" in HTMLButtonElement.prototype)) {
        document.querySelectorAll("button[command='show-modal']").forEach(function (button) {
            button.addEventListener("click", function () {
                var dialog = document.getElementById(button.getAttribute("commandfor") || "");
                if (dialog && typeof dialog.showModal === "function") dialog.showModal();
            });
        });
    }

    if (!("closedBy" in HTMLDialogElement.prototype)) {
        var outside = function (event, dialog) {
            var rect = dialog.getBoundingClientRect();
            return event.clientX < rect.left || event.clientX > rect.right || event.clientY < rect.top || event.clientY > rect.bottom;
        };
        document.querySelectorAll("dialog[closedby='any']").forEach(function (dialog) {
            var pressedOutside = false;
            dialog.addEventListener("pointerdown", function (event) { pressedOutside = outside(event, dialog); });
            dialog.addEventListener("pointerup", function (event) {
                if (pressedOutside && outside(event, dialog)) dialog.close();
            });
        });
    }
})();
