(function () {
    if (!document.body || !document.body.classList.contains("public-site")) return;
    if (typeof window.Lenis !== "function") return;

    var motion = window.matchMedia("(prefers-reduced-motion: reduce)");
    var lenis = null;

    function start() {
        if (lenis || motion.matches) return;
        lenis = new window.Lenis({
            autoRaf: true,
            anchors: true,
            allowNestedScroll: true,
            stopInertiaOnNavigate: true,
            prevent: function (node) {
                return !!(node.classList && node.classList.contains("uom-map"));
            }
        });
    }

    function stop() {
        if (!lenis) return;
        lenis.destroy();
        lenis = null;
    }

    function sync() {
        if (motion.matches) stop();
        else start();
    }

    if (typeof motion.addEventListener === "function") {
        motion.addEventListener("change", sync);
    } else if (typeof motion.addListener === "function") {
        motion.addListener(sync);
    }

    sync();
})();
