(function () {
    var roots = document.querySelectorAll("[data-home-showcase]");
    if (!roots.length) return;

    var motionQuery = window.matchMedia("(prefers-reduced-motion: reduce)");

    roots.forEach(function (root) {
        if (root.dataset.showcaseReady === "true") return;
        var track = root.querySelector("[data-home-showcase-track]");
        if (!track) return;
        var slides = Array.prototype.slice.call(track.children);
        if (slides.length < 2) return;

        root.dataset.showcaseReady = "true";
        var looping = track.hasAttribute("data-loop") && slides.length >= 3;
        var prevBtn = root.querySelector('[data-direction="previous"]');
        var nextBtn = root.querySelector('[data-direction="next"]');
        var status = root.querySelector("[data-home-showcase-status]");
        var markerNav = root.querySelector("[data-home-showcase-markers]");
        var markerButtons = [];
        var pendingIndex = null;
        var markerIndex = -1;
        var announcedIndex = 0;
        var userActivated = false;
        var booting = true;
        var compensating = false;
        var settling = false;
        var trip = false;
        var heldDirection = null;
        var requestedLeft = 0;
        var startLeft = 0;
        var markerFrame = 0;

        if (looping && window.CSS && CSS.supports && !CSS.supports("order: sibling-count()")) {
            track.style.setProperty("--children-count", String(slides.length));
        }

        function motionBehavior() {
            return motionQuery.matches ? "auto" : "smooth";
        }

        function deltaToCenter(slide) {
            var trackRect = track.getBoundingClientRect();
            var slideRect = slide.getBoundingClientRect();
            return (slideRect.left + slideRect.width / 2) - (trackRect.left + trackRect.width / 2);
        }

        function nearestIndex() {
            var best = 0;
            var bestAbs = Infinity;
            for (var i = 0; i < slides.length; i++) {
                var distance = Math.abs(deltaToCenter(slides[i]));
                if (distance < bestAbs) {
                    bestAbs = distance;
                    best = i;
                }
            }
            return best;
        }

        function visualIndexes() {
            var items = slides.map(function (slide, index) {
                return { index: index, x: slide.getBoundingClientRect().left };
            });
            items.sort(function (a, b) { return a.x - b.x; });
            return items.map(function (item) { return item.index; });
        }

        function setMarker(index) {
            if (index === markerIndex) return;
            markerIndex = index;
            for (var i = 0; i < markerButtons.length; i++) {
                if (i === index) markerButtons[i].setAttribute("aria-current", "true");
                else markerButtons[i].removeAttribute("aria-current");
            }
        }

        function announce(index) {
            if (!status || !userActivated || index === announcedIndex) return;
            announcedIndex = index;
            status.textContent = "Slayt " + (index + 1) + " / " + slides.length;
        }

        function setDisabled(button, disabled, other) {
            if (!button) return;
            var hadFocus = document.activeElement === button;
            button.disabled = disabled;
            if (disabled && hadFocus && other && !other.disabled) other.focus();
        }

        function updateDisabled(index) {
            if (!prevBtn || !nextBtn) return;
            if (looping) {
                prevBtn.disabled = false;
                nextBtn.disabled = false;
                return;
            }
            setDisabled(prevBtn, index <= 0, nextBtn);
            setDisabled(nextBtn, index >= slides.length - 1, prevBtn);
        }

        // Sıra değişirken görüntü yerinde kalsın diye kaydırma anında telafi edilir.
        // overflow-x burada kapatılmaz: Chrome'da kapatıp açmak kabın scrollend olayını
        // kalıcı olarak susturuyor, döngü de ilk adımdan sonra donup kalıyordu.
        function shiftForParking(apply) {
            var index = nearestIndex();
            var before = slides[index].getBoundingClientRect().left;
            var scrollBefore = track.scrollLeft;
            compensating = true;
            track.style.scrollBehavior = "auto";
            track.style.scrollSnapType = "none";
            apply();
            var delta = slides[index].getBoundingClientRect().left - before;
            track.scrollLeft = scrollBefore + delta;
            track.style.scrollSnapType = "";
            var fix = deltaToCenter(slides[index]);
            if (Math.abs(fix) > 2) track.scrollLeft += fix;
            window.requestAnimationFrame(function () {
                window.requestAnimationFrame(function () {
                    track.style.scrollBehavior = "";
                    compensating = false;
                });
            });
        }

        function centerSlide(index) {
            var delta = deltaToCenter(slides[index]);
            if (Math.abs(delta) <= 2) return;
            compensating = true;
            track.style.scrollBehavior = "auto";
            track.style.scrollSnapType = "none";
            track.scrollLeft += delta;
            track.style.scrollSnapType = "";
            window.requestAnimationFrame(function () {
                window.requestAnimationFrame(function () {
                    track.style.scrollBehavior = "";
                    compensating = false;
                });
            });
        }

        function onSettle() {
            if (booting || compensating || settling) return;
            if (pendingIndex !== null && Math.abs(requestedLeft - startLeft) > 2 && Math.abs(track.scrollLeft - startLeft) < 2) {
                return;
            }

            settling = true;
            var index = pendingIndex !== null ? pendingIndex : nearestIndex();
            var replay = trip ? heldDirection : null;
            trip = false;
            heldDirection = null;
            if (looping) {
                shiftForParking(function () {
                    track.style.setProperty("--current", String(index));
                });
                centerSlide(index);
            }
            setMarker(index);
            updateDisabled(index);
            announce(index);
            pendingIndex = null;
            settling = false;
            if (replay) step(replay);
        }

        function scrollToSlide(index, fromMarker, announceMove) {
            if (announceMove !== false) userActivated = true;
            var current = pendingIndex === null ? nearestIndex() : pendingIndex;
            pendingIndex = index;
            setMarker(index);
            if (fromMarker && looping && index !== current) {
                trip = true;
                shiftForParking(function () {
                    track.style.setProperty("--current", "initial");
                });
            }
            var delta = deltaToCenter(slides[index]);
            startLeft = track.scrollLeft;
            requestedLeft = startLeft + delta;
            if (Math.abs(delta) < 1) {
                pendingIndex = null;
                onSettle();
                return;
            }
            track.scrollBy({ left: delta, behavior: motionBehavior() });
        }

        function step(direction, announceMove) {
            var order = visualIndexes();
            var current = pendingIndex === null ? nearestIndex() : pendingIndex;
            var pos = order.indexOf(current);
            if (pos < 0) pos = 0;
            var nextPos = direction === "next" ? pos + 1 : pos - 1;
            if (nextPos < 0 || nextPos >= order.length) {
                if (announceMove === false && slides.length > 1) {
                    var wrapped = direction === "next" ? order[0] : order[order.length - 1];
                    if (wrapped !== current) scrollToSlide(wrapped, false, false);
                }
                return;
            }
            scrollToSlide(order[nextPos], false, announceMove);
        }

        function onControl(direction) {
            userActivated = true;
            if (trip) {
                heldDirection = direction;
                return;
            }
            step(direction);
        }

        if (markerNav) {
            slides.forEach(function (slide, index) {
                var button = document.createElement("button");
                button.type = "button";
                button.setAttribute("aria-label", slide.getAttribute("data-marker-name") || ("Slayt " + (index + 1)));
                button.addEventListener("click", function () {
                    userActivated = true;
                    scrollToSlide(index, true);
                });
                markerNav.appendChild(button);
                markerButtons.push(button);
            });
        }

        if (prevBtn) prevBtn.addEventListener("click", function () { onControl("previous"); });
        if (nextBtn) nextBtn.addEventListener("click", function () { onControl("next"); });

        track.addEventListener("pointerdown", function () { userActivated = true; });
        track.addEventListener("wheel", function (event) {
            if (event.ctrlKey) return;
            if (Math.abs(event.deltaX) >= Math.abs(event.deltaY)) {
                userActivated = true;
                return;
            }
            if (!event.cancelable) return;
            event.preventDefault();
            var rootHtml = document.documentElement;
            var lenisActive = rootHtml.classList.contains("lenis") && !rootHtml.classList.contains("lenis-stopped");
            if (lenisActive) return;
            var dy = event.deltaY;
            if (event.deltaMode === 1) dy *= 16;
            else if (event.deltaMode === 2) dy *= window.innerHeight;
            window.scrollBy(0, dy);
        }, { passive: false });
        track.addEventListener("keydown", function () { userActivated = true; });

        track.addEventListener("scroll", function () {
            if (pendingIndex !== null || markerFrame) return;
            markerFrame = window.requestAnimationFrame(function () {
                markerFrame = 0;
                if (pendingIndex !== null) return;
                setMarker(nearestIndex());
            });
        }, { passive: true });

        if ("onscrollend" in window) {
            // Lenis, kendi kaydırmadığı anlarda window üzerinde yakalama evresinde
            // scrollend'in yayılmasını durduruyor; olay kaba hiç ulaşmıyordu. Aynı düğümdeki
            // dinleyiciler stopPropagation'dan etkilenmediği için window'da yakalanır.
            window.addEventListener("scrollend", function (event) {
                if (event.target === track) onSettle();
            }, true);
        } else {
            var timer = 0;
            track.addEventListener("scroll", function () {
                window.clearTimeout(timer);
                timer = window.setTimeout(onSettle, 140);
            }, { passive: true });
        }

        if (looping) {
            shiftForParking(function () {
                track.style.setProperty("--current", "0");
            });
        }
        setMarker(0);
        updateDisabled(0);
        booting = false;

        var autoplayMs = 6000;
        var autoplayId = 0;
        var hoverPaused = false;
        var focusPaused = false;

        function controlFocused() {
            var active = document.activeElement;
            return !!active && active !== document.body && root.contains(active);
        }

        function autoplayBlocked() {
            return motionQuery.matches || hoverPaused || focusPaused || controlFocused();
        }

        function stopAutoplay() {
            if (!autoplayId) return;
            window.clearInterval(autoplayId);
            autoplayId = 0;
        }

        function startAutoplay() {
            stopAutoplay();
            if (autoplayBlocked()) return;
            autoplayId = window.setInterval(function () {
                if (autoplayBlocked() || pendingIndex !== null || settling || compensating || trip) return;
                step("next", false);
            }, autoplayMs);
        }

        function setHoverPaused(event, paused) {
            if (event.pointerType === "touch") return;
            hoverPaused = paused;
            if (paused) stopAutoplay();
            else startAutoplay();
        }

        root.addEventListener("pointerenter", function (event) { setHoverPaused(event, true); });
        root.addEventListener("pointerleave", function (event) { setHoverPaused(event, false); });
        root.addEventListener("pointerdown", function (event) {
            if (event.pointerType !== "touch") return;
            hoverPaused = true;
            stopAutoplay();
        });
        root.addEventListener("pointerup", endTouch);
        root.addEventListener("pointercancel", endTouch);

        function endTouch(event) {
            if (event.pointerType !== "touch") return;
            hoverPaused = false;
            startAutoplay();
        }

        root.addEventListener("focusin", function () {
            focusPaused = true;
            stopAutoplay();
        });
        root.addEventListener("focusout", function (event) {
            if (event.relatedTarget && root.contains(event.relatedTarget)) return;
            focusPaused = false;
            startAutoplay();
        });

        if (typeof motionQuery.addEventListener === "function") {
            motionQuery.addEventListener("change", startAutoplay);
        } else if (typeof motionQuery.addListener === "function") {
            motionQuery.addListener(startAutoplay);
        }

        startAutoplay();
    });
})();
