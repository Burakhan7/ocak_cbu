(function () {
    var root = document.querySelector("[data-district-explorer]");
    if (!root) {
        return;
    }

    var buttons = root.querySelectorAll("[data-district]");
    var empty = root.querySelector("[data-district-empty]");
    var body = root.querySelector("[data-district-body]");
    var nameEl = root.querySelector("[data-district-name]");
    var slot = root.querySelector("[data-district-map-slot]");
    if (!empty || !body || !nameEl || !slot) {
        return;
    }

    buttons.forEach(function (button) {
        var path = button.querySelector("path");
        if (path) {
            path.addEventListener("pointerleave", function () {
                button.classList.add("is-labeled");
            });
        }
        button.addEventListener("click", function () {
            buttons.forEach(function (other) {
                var selected = other === button;
                other.classList.toggle("is-selected", selected);
                other.setAttribute("aria-pressed", selected ? "true" : "false");
            });
            empty.hidden = true;
            body.hidden = false;
            nameEl.textContent = button.getAttribute("data-name") || "";
            showFact("president", button.getAttribute("data-president"));
            showFact("address", button.getAttribute("data-address"));
            showFact("phone", button.getAttribute("data-phone"));
            showMap(button);
            var note = body.querySelector("[data-district-missing]");
            if (note) note.hidden = hasDistrictDetails(button);
        });
    });

    function attrText(button, name) {
        var value = button.getAttribute(name);
        return value ? String(value).trim() : "";
    }

    function hasMapLocation(button) {
        if (!button.hasAttribute("data-lat") || !button.hasAttribute("data-lng")) {
            return false;
        }
        var lat = Number(button.getAttribute("data-lat"));
        var lng = Number(button.getAttribute("data-lng"));
        return Number.isFinite(lat) && Number.isFinite(lng);
    }

    function hasDistrictDetails(button) {
        return !!(attrText(button, "data-president")
            || attrText(button, "data-address")
            || attrText(button, "data-phone")
            || hasMapLocation(button));
    }

    function showFact(name, value) {
        var row = body.querySelector('[data-field="' + name + '"]');
        if (!row) {
            return;
        }
        var text = value ? String(value).trim() : "";
        var output = row.querySelector("[data-field-value]");
        if (!text) {
            row.hidden = true;
            if (output) {
                output.textContent = "";
            }
            if (output && output.tagName === "A") {
                output.removeAttribute("href");
            }
            return;
        }
        row.hidden = false;
        if (!output) {
            return;
        }
        output.textContent = text;
        if (output.tagName === "A") {
            var href = phoneHref(text);
            if (href) {
                output.setAttribute("href", href);
            } else {
                output.removeAttribute("href");
            }
        }
    }

    function phoneHref(value) {
        var dial = String(value).replace(/[^\d+]/g, "");
        if (!dial) {
            return "";
        }
        if (dial.charAt(0) === "+") {
            dial = "+" + dial.slice(1).replace(/\+/g, "");
        } else {
            dial = dial.replace(/\+/g, "");
        }
        return dial ? "tel:" + dial : "";
    }

    function showMap(button) {
        slot.replaceChildren();
        if (!button.hasAttribute("data-lat") || !button.hasAttribute("data-lng")) {
            slot.hidden = true;
            return;
        }
        var lat = Number(button.getAttribute("data-lat"));
        var lng = Number(button.getAttribute("data-lng"));
        if (!Number.isFinite(lat) || !Number.isFinite(lng)) {
            slot.hidden = true;
            return;
        }
        slot.hidden = false;
        var key = root.getAttribute("data-uom-maps-key") || "";
        if (!key) {
            var note = document.createElement("div");
            note.className = "alert alert-warning uom-map-notice";
            note.setAttribute("role", "status");
            note.textContent = "Google Haritalar anahtarı tanımlı değil. Harita gösterilemiyor.";
            slot.appendChild(note);
            return;
        }
        var map = document.createElement("div");
        map.className = "uom-map uom-map--mini";
        map.setAttribute("data-uom-map", "");
        map.setAttribute("data-lenis-prevent-wheel", "");
        map.setAttribute("data-mode", "display");
        map.setAttribute("data-api-key", key);
        map.setAttribute("data-lat", String(lat));
        map.setAttribute("data-lng", String(lng));
        var pin = {
            title: button.getAttribute("data-name") || "",
            lat: lat,
            lng: lng
        };
        var address = button.getAttribute("data-address");
        var phone = button.getAttribute("data-phone");
        if (address) {
            pin.line1 = address;
        }
        if (phone) {
            pin.line2 = phone;
        }
        map.setAttribute("data-pins", JSON.stringify([pin]));
        map.setAttribute("role", "region");
        map.setAttribute("aria-label", (pin.title || "İlçe") + " konumu");
        slot.appendChild(map);
        if (typeof window.uomMountGoogleMap === "function") {
            window.uomMountGoogleMap(map);
        }
    }
})();
