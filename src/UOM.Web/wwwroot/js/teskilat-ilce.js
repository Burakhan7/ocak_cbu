(function () {
    var slug = document.body.getAttribute("data-slug") || "";
    var cards = document.querySelectorAll(".teskilat-ilce [data-task]");

    function openCard(card) {
        if (!window.TeskilatMerkez || !window.TeskilatMerkez.openLive) return;
        window.TeskilatMerkez.openLive(slug, card.getAttribute("data-task"));
    }

    Array.prototype.forEach.call(cards, function (card) {
        card.addEventListener("click", function (event) {
            if (event.target.closest("a, button")) return;
            openCard(card);
        });
        card.addEventListener("keydown", function (event) {
            if (event.key !== "Enter" && event.key !== " ") return;
            event.preventDefault();
            openCard(card);
        });
    });
})();
