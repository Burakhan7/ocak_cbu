(function () {
    var pool = document.getElementById("teskilat-pool");
    var hubEl = document.getElementById("teskilat-hub");
    var svg = document.getElementById("teskilat-wires");
    if (!pool || !hubEl || !svg) return;

    var nodes = Array.prototype.slice.call(pool.querySelectorAll(".teskilat-board__node"));
    if (!nodes.length) return;

    var reduced = window.matchMedia("(prefers-reduced-motion: reduce)").matches;
    var gap = 10;
    var pad = 14;
    var colors = { verildi: "#6b7280", suruyor: "#c45c00", bitti: "#1f7a3f" };
    var cableMax = 0;
    var cards = nodes.map(function (node, index) {
        return {
            node: node,
            card: node.querySelector(".teskilat-board__node-card") || node,
            cables: Array.prototype.slice.call(node.querySelectorAll(".teskilat-board__cable")).map(function (el, cableIndex) {
                var kind = "verildi";
                if (el.classList.contains("teskilat-board__cable--suruyor")) kind = "suruyor";
                else if (el.classList.contains("teskilat-board__cable--bitti")) kind = "bitti";
                var glow = document.createElementNS("http://www.w3.org/2000/svg", "path");
                var flow = document.createElementNS("http://www.w3.org/2000/svg", "path");
                glow.setAttribute("class", "teskilat-wire teskilat-wire--glow");
                flow.setAttribute("class", "teskilat-wire teskilat-wire--flow");
                glow.setAttribute("stroke", colors[kind]);
                flow.setAttribute("stroke", colors[kind]);
                svg.appendChild(glow);
                svg.appendChild(flow);
                return { el: el, index: cableIndex, glow: glow, flow: flow };
            }),
            index: index,
            cx: 0,
            cy: 0,
            w: 0,
            h: 0,
            vx: 0,
            vy: 0,
            dragging: false,
            ox: 0,
            oy: 0
        };
    });

    var pointer = null;
    var dragCard = null;
    var dragSlop = 6;

    function metrics() {
        var poolRect = pool.getBoundingClientRect();
        var hubRect = hubEl.getBoundingClientRect();
        var style = window.getComputedStyle(pool);
        return {
            poolRect: poolRect,
            hubRect: hubRect,
            width: pool.clientWidth,
            height: pool.clientHeight,
            left: poolRect.left + (parseFloat(style.borderLeftWidth) || 0),
            top: poolRect.top + (parseFloat(style.borderTopWidth) || 0)
        };
    }

    function hubAnchor(m) {
        return {
            x: m.hubRect.left + m.hubRect.width / 2 - m.left,
            y: m.hubRect.bottom - m.top
        };
    }

    function sizeCards(m) {
        var hub = hubAnchor(m);
        var maxW = m.hubRect.width / 2;
        var maxH = m.hubRect.height / 2;
        var below = Math.max(0, m.height - Math.max(hub.y, 0));
        var drop = Math.max(84, Math.min(150, below * 0.28));
        var topInset = hub.y + drop;
        var dy = Math.max(0, topInset - hub.y);
        var reach = Math.sqrt(Math.max(0, cableMax * cableMax - dy * dy));
        var innerW = Math.max(1, Math.min(m.width - pad * 2, reach * 2));
        var innerH = Math.max(1, m.height - topInset - pad);
        var n = cards.length;
        var bestScale = 0;
        var bestCols = 1;
        var cols;
        for (cols = 1; cols <= n; cols++) {
            var rows = Math.ceil(n / cols);
            var scale = Math.min(
                1,
                (innerW - gap * (cols - 1)) / (cols * maxW),
                (innerH - gap * (rows - 1)) / (rows * maxH));
            if (scale > bestScale + 0.001) {
                bestScale = scale;
                bestCols = cols;
            } else if (Math.abs(scale - bestScale) <= 0.001 && cols > bestCols) {
                bestCols = cols;
            }
        }
        if (!(bestScale > 0) || !isFinite(bestScale)) bestScale = 0.2;
        var w = maxW * bestScale;
        var h = maxH * bestScale;
        cards.forEach(function (card) {
            card.w = w;
            card.h = h;
            card.node.style.width = w + "px";
            card.node.style.height = h + "px";
            card.node.style.fontSize = Math.max(8, h * 0.42) + "px";
        });
        return bestCols;
    }

    function rememberCable(m) {
        var hub = hubAnchor(m);
        var below = Math.max(80, m.height - Math.min(hub.y, m.height));
        cableMax = Math.hypot(m.width * 0.34, below * 0.86);
    }

    function clampCable(m, card) {
        var hub = hubAnchor(m);
        var ax = card.cx;
        var ay = card.cy - card.h / 2;
        var dx = ax - hub.x;
        var dy = ay - hub.y;
        var dist = Math.hypot(dx, dy);
        if (dist > cableMax && dist > 0) {
            var k = cableMax / dist;
            card.cx = hub.x + dx * k;
            card.cy = hub.y + dy * k + card.h / 2;
            card.vx = 0;
            card.vy = 0;
        }
    }

    function clampPool(m, card) {
        var minX = pad + card.w / 2;
        var maxX = m.width - pad - card.w / 2;
        var minY = pad + card.h / 2;
        var maxY = m.height - pad - card.h / 2;
        var x = card.cx;
        var y = card.cy;
        card.cx = minX > maxX ? m.width / 2 : Math.min(maxX, Math.max(minX, card.cx));
        card.cy = minY > maxY ? m.height / 2 : Math.min(maxY, Math.max(minY, card.cy));
        if (card.cx !== x) card.vx = 0;
        if (card.cy !== y) card.vy = 0;
    }

    function clampCard(m, card) {
        clampCable(m, card);
        clampPool(m, card);
        clampCable(m, card);
    }

    function pushBetween(a, b) {
        var dx = b.cx - a.cx;
        var dy = b.cy - a.cy;
        var overlapX = (a.w + b.w) / 2 + gap - Math.abs(dx);
        var overlapY = (a.h + b.h) / 2 + gap - Math.abs(dy);
        if (overlapX <= 0 || overlapY <= 0) return null;
        var sx = dx < 0 ? -1 : 1;
        var sy = dy < 0 ? -1 : 1;
        if (dx === 0) sx = a.index < b.index ? -1 : 1;
        if (dy === 0) sy = a.index < b.index ? -1 : 1;
        if (overlapX < overlapY) return { x: sx * overlapX, y: 0 };
        return { x: 0, y: sy * overlapY };
    }

    function separate(m) {
        var i;
        var j;
        for (i = 0; i < cards.length; i++) {
            for (j = i + 1; j < cards.length; j++) {
                var a = cards[i];
                var b = cards[j];
                var push = pushBetween(a, b);
                if (!push) continue;
                if (a.dragging && !b.dragging) {
                    b.cx += push.x;
                    b.cy += push.y;
                    b.vx += push.x * 0.2;
                    b.vy += push.y * 0.2;
                    clampCard(m, b);
                } else if (b.dragging && !a.dragging) {
                    a.cx -= push.x;
                    a.cy -= push.y;
                    a.vx -= push.x * 0.2;
                    a.vy -= push.y * 0.2;
                    clampCard(m, a);
                } else if (!a.dragging && !b.dragging) {
                    a.cx -= push.x * 0.5;
                    a.cy -= push.y * 0.5;
                    b.cx += push.x * 0.5;
                    b.cy += push.y * 0.5;
                    a.vx -= push.x * 0.1;
                    a.vy -= push.y * 0.1;
                    b.vx += push.x * 0.1;
                    b.vy += push.y * 0.1;
                    clampCard(m, a);
                    clampCard(m, b);
                }
                push = pushBetween(a, b);
                if (!push) continue;
                if (a.dragging) {
                    b.cx += push.x;
                    b.cy += push.y;
                    clampCard(m, b);
                    push = pushBetween(a, b);
                    if (push) {
                        a.cx -= push.x;
                        a.cy -= push.y;
                        clampCard(m, a);
                    }
                } else if (b.dragging) {
                    a.cx -= push.x;
                    a.cy -= push.y;
                    clampCard(m, a);
                    push = pushBetween(a, b);
                    if (push) {
                        b.cx += push.x;
                        b.cy += push.y;
                        clampCard(m, b);
                    }
                }
            }
        }
    }

    function integrate(m) {
        cards.forEach(function (card) {
            if (card.dragging) return;
            card.cx += card.vx;
            card.cy += card.vy;
            card.vx *= 0.76;
            card.vy *= 0.76;
            if (Math.abs(card.vx) < 0.03) card.vx = 0;
            if (Math.abs(card.vy) < 0.03) card.vy = 0;
            clampCard(m, card);
        });
    }

    function place(m, cols) {
        var hub = hubAnchor(m);
        var w = cards[0].w;
        var h = cards[0].h;
        var gridW = cols * w + (cols - 1) * gap;
        var originX = (m.width - gridW) / 2 + w / 2;
        var below = Math.max(0, m.height - Math.max(hub.y, 0));
        var drop = Math.max(84, Math.min(150, below * 0.28));
        var originY = hub.y + drop + h / 2;
        cards.forEach(function (card, i) {
            card.cx = originX + (i % cols) * (w + gap);
            card.cy = originY + Math.floor(i / cols) * (h + gap);
            card.vx = 0;
            card.vy = 0;
            clampCard(m, card);
        });
        var n;
        for (n = 0; n < 40; n++) separate(m);
    }

    function pointOnCurve(x1, y1, c1x, c1y, c2x, c2y, x2, y2, t) {
        var u = 1 - t;
        return {
            x: u * u * u * x1 + 3 * u * u * t * c1x + 3 * u * t * t * c2x + t * t * t * x2,
            y: u * u * u * y1 + 3 * u * u * t * c1y + 3 * u * t * t * c2y + t * t * t * y2
        };
    }

    function draw(m, time) {
        var hub = hubAnchor(m);
        svg.setAttribute("viewBox", "0 0 " + m.width + " " + m.height);
        svg.style.width = m.width + "px";
        svg.style.height = m.height + "px";
        cards.forEach(function (card) {
            card.node.style.left = (card.cx - card.w / 2) + "px";
            card.node.style.top = (card.cy - card.h / 2) + "px";
            var count = card.cables.length || 1;
            card.cables.forEach(function (cable, i) {
                var spread = (i - (count - 1) / 2) * Math.min(36, Math.max(20, card.w * 0.34));
                var x1 = hub.x;
                var y1 = hub.y;
                var x2 = card.cx + spread;
                var y2 = card.cy - card.h / 2;
                var dx = x2 - x1;
                var dy = y2 - y1;
                var dist = Math.hypot(dx, dy) || 1;
                var sway = reduced ? 0 : Math.sin(time / 540 + card.index * 0.8 + i) * 7;
                var nx = -dy / dist;
                var ny = dx / dist;
                var c1x = x1 + dx * 0.34 + nx * sway;
                var c1y = y1 + dy * 0.34 + ny * sway;
                var c2x = x1 + dx * 0.7 - nx * sway * 0.6;
                var c2y = y1 + dy * 0.7 - ny * sway * 0.6;
                var d = "M " + x1.toFixed(1) + " " + y1.toFixed(1)
                    + " C " + c1x.toFixed(1) + " " + c1y.toFixed(1)
                    + ", " + c2x.toFixed(1) + " " + c2y.toFixed(1)
                    + ", " + x2.toFixed(1) + " " + y2.toFixed(1);
                cable.glow.setAttribute("d", d);
                cable.flow.setAttribute("d", d);
                var along = count === 1 ? 0.62 : 0.5 + i * 0.18;
                var mid = pointOnCurve(x1, y1, c1x, c1y, c2x, c2y, x2, y2, along);
                cable.el.style.left = (mid.x - (card.cx - card.w / 2)) + "px";
                cable.el.style.top = (mid.y - (card.cy - card.h / 2)) + "px";
            });
        });
    }

    function findConnected(slug) {
        var i;
        for (i = 0; i < cards.length; i++) {
            var nodeCard = cards[i].card;
            if (nodeCard.getAttribute("data-slug") === slug && nodeCard.getAttribute("data-card") !== "askida") return cards[i];
        }
        return null;
    }

    function findSuspended(slug, taskId) {
        var id = String(taskId);
        var i;
        for (i = 0; i < cards.length; i++) {
            var nodeCard = cards[i].card;
            if (nodeCard.getAttribute("data-card") === "askida" && nodeCard.getAttribute("data-slug") === slug && nodeCard.getAttribute("data-task-id") === id) return cards[i];
        }
        return null;
    }

    function siblingText(slug, selector, fallback) {
        var i;
        for (i = 0; i < cards.length; i++) {
            if (cards[i].card.getAttribute("data-slug") !== slug) continue;
            var el = cards[i].card.querySelector(selector);
            if (el && el.textContent) return el.textContent;
        }
        return fallback || "";
    }

    function paintCard(card) {
        var nodeCard = card.card;
        nodeCard.classList.remove(
            "teskilat-board__node-card--verildi",
            "teskilat-board__node-card--suruyor",
            "teskilat-board__node-card--bitti",
            "teskilat-board__node-card--askida");
        if (!card.cables.length) {
            nodeCard.classList.add("teskilat-board__node-card--askida");
            return;
        }
        var kind = "verildi";
        var first = card.cables[0].el;
        if (first.classList.contains("teskilat-board__cable--suruyor")) kind = "suruyor";
        else if (first.classList.contains("teskilat-board__cable--bitti")) kind = "bitti";
        nodeCard.classList.add("teskilat-board__node-card--" + kind);
    }

    function dropCable(card, taskId) {
        var id = String(taskId);
        card.cables = card.cables.filter(function (cable) {
            if (cable.el.getAttribute("data-task-id") !== id) return true;
            if (cable.glow.parentNode) cable.glow.parentNode.removeChild(cable.glow);
            if (cable.flow.parentNode) cable.flow.parentNode.removeChild(cable.flow);
            if (cable.el.parentNode) cable.el.parentNode.removeChild(cable.el);
            return false;
        });
        paintCard(card);
    }

    function addCable(card, taskId, title, state, kind) {
        var id = String(taskId);
        var i;
        for (i = 0; i < card.cables.length; i++) {
            if (card.cables[i].el.getAttribute("data-task-id") === id) {
                paintCard(card);
                return;
            }
        }
        if (kind !== "suruyor" && kind !== "verildi") kind = "verildi";
        var el = document.createElement("div");
        el.className = "teskilat-board__cable teskilat-board__cable--" + kind;
        el.setAttribute("data-task-id", id);
        var titleEl = document.createElement("span");
        titleEl.className = "teskilat-board__cable-title";
        titleEl.textContent = title || "";
        var stateEl = document.createElement("span");
        stateEl.className = "teskilat-board__cable-state";
        stateEl.textContent = state || "";
        el.appendChild(titleEl);
        el.appendChild(stateEl);
        card.node.insertBefore(el, card.card);
        var glow = document.createElementNS("http://www.w3.org/2000/svg", "path");
        var flow = document.createElementNS("http://www.w3.org/2000/svg", "path");
        glow.setAttribute("class", "teskilat-wire teskilat-wire--glow");
        flow.setAttribute("class", "teskilat-wire teskilat-wire--flow");
        glow.setAttribute("stroke", colors[kind] || colors.verildi);
        flow.setAttribute("stroke", colors[kind] || colors.verildi);
        svg.appendChild(glow);
        svg.appendChild(flow);
        card.cables.push({ el: el, index: card.cables.length, glow: glow, flow: flow });
        paintCard(card);
    }

    function showEmptyPool() {
        pool.hidden = true;
        var stage = document.getElementById("teskilat-stage");
        if (!stage || stage.querySelector(".teskilat-board__empty")) return;
        var empty = document.createElement("p");
        empty.className = "teskilat-board__empty";
        empty.textContent = "Aktif görev yok.";
        stage.appendChild(empty);
    }

    function showPool() {
        pool.hidden = false;
        var stage = document.getElementById("teskilat-stage");
        var empty = stage ? stage.querySelector(".teskilat-board__empty") : null;
        if (empty && empty.parentNode) empty.parentNode.removeChild(empty);
    }

    function removeCard(card) {
        card.cables.forEach(function (cable) {
            if (cable.glow.parentNode) cable.glow.parentNode.removeChild(cable.glow);
            if (cable.flow.parentNode) cable.flow.parentNode.removeChild(cable.flow);
        });
        if (card.node.parentNode) card.node.parentNode.removeChild(card.node);
        cards = cards.filter(function (item) { return item !== card; });
    }

    function describe(node, index) {
        return {
            node: node,
            card: node.querySelector(".teskilat-board__node-card") || node,
            cables: Array.prototype.slice.call(node.querySelectorAll(".teskilat-board__cable")).map(function (el, cableIndex) {
                var kind = "verildi";
                if (el.classList.contains("teskilat-board__cable--suruyor")) kind = "suruyor";
                else if (el.classList.contains("teskilat-board__cable--bitti")) kind = "bitti";
                var glow = document.createElementNS("http://www.w3.org/2000/svg", "path");
                var flow = document.createElementNS("http://www.w3.org/2000/svg", "path");
                glow.setAttribute("class", "teskilat-wire teskilat-wire--glow");
                flow.setAttribute("class", "teskilat-wire teskilat-wire--flow");
                glow.setAttribute("stroke", colors[kind]);
                flow.setAttribute("stroke", colors[kind]);
                svg.appendChild(glow);
                svg.appendChild(flow);
                return { el: el, index: cableIndex, glow: glow, flow: flow };
            }),
            index: index,
            cx: 0,
            cy: 0,
            w: 0,
            h: 0,
            vx: 0,
            vy: 0,
            dragging: false,
            ox: 0,
            oy: 0
        };
    }

    function adopt(node) {
        var card = describe(node, cards.length);
        cards.push(card);
        watch(card);
        return card;
    }

    function nodeList() {
        return pool.querySelector(".teskilat-board__nodes");
    }

    function addSuspended(slug, taskId, title, name, monogram) {
        var list = nodeList();
        if (!list) return null;
        var li = document.createElement("li");
        li.className = "teskilat-board__node";
        var link = document.createElement("a");
        link.className = "teskilat-board__node-card teskilat-board__node-card--askida";
        link.id = "askida-" + slug + "-" + taskId;
        link.href = "/teskilat-alani/ilce/" + encodeURIComponent(slug) + "?gorev=" + taskId;
        link.setAttribute("data-slug", slug);
        link.setAttribute("data-card", "askida");
        link.setAttribute("data-task-id", String(taskId));
        link.setAttribute("draggable", "false");
        var live = document.createElement("span");
        live.className = "teskilat-board__live";
        live.setAttribute("aria-hidden", "true");
        var logo = document.createElement("span");
        logo.className = "teskilat-board__logo teskilat-board__logo--card";
        logo.setAttribute("aria-hidden", "true");
        logo.textContent = siblingText(slug, ".teskilat-board__logo", monogram);
        var copy = document.createElement("span");
        copy.className = "teskilat-board__node-copy";
        var nameEl = document.createElement("p");
        nameEl.className = "teskilat-board__node-name";
        nameEl.textContent = siblingText(slug, ".teskilat-board__node-name", name);
        var taskEl = document.createElement("p");
        taskEl.className = "teskilat-board__node-task";
        taskEl.textContent = title || "";
        copy.appendChild(nameEl);
        copy.appendChild(taskEl);
        link.appendChild(live);
        link.appendChild(logo);
        link.appendChild(copy);
        li.appendChild(link);
        list.appendChild(li);
        return adopt(li);
    }

    function addConnected(slug, name, monogram) {
        var list = nodeList();
        if (!list) return null;
        var li = document.createElement("li");
        li.className = "teskilat-board__node";
        var link = document.createElement("a");
        link.className = "teskilat-board__node-card teskilat-board__node-card--verildi";
        link.id = "bagli-" + slug;
        link.href = "/teskilat-alani/ilce/" + encodeURIComponent(slug);
        link.setAttribute("data-slug", slug);
        link.setAttribute("data-card", "bagli");
        link.setAttribute("draggable", "false");
        var live = document.createElement("span");
        live.className = "teskilat-board__live";
        live.setAttribute("aria-hidden", "true");
        var logo = document.createElement("span");
        logo.className = "teskilat-board__logo teskilat-board__logo--card";
        logo.setAttribute("aria-hidden", "true");
        logo.textContent = siblingText(slug, ".teskilat-board__logo", monogram);
        var nameEl = document.createElement("p");
        nameEl.className = "teskilat-board__node-name";
        nameEl.textContent = siblingText(slug, ".teskilat-board__node-name", name);
        link.appendChild(live);
        link.appendChild(logo);
        link.appendChild(nameEl);
        li.appendChild(link);
        list.appendChild(li);
        return adopt(li);
    }

    function settle() {
        if (!cards.length) showEmptyPool();
        else {
            showPool();
            layout(true);
        }
    }

    window.TeskilatPool = {
        detach: function (slug, taskId) {
            var card = findConnected(slug);
            if (!card) return;
            dropCable(card, taskId);
            if (!card.cables.length) removeCard(card);
            settle();
        },
        attach: function (slug, taskId, title, state, kind) {
            var card = findConnected(slug);
            if (card) addCable(card, taskId, title, state, kind);
        },
        remove: function (slug) {
            var card = findConnected(slug);
            if (!card) return;
            removeCard(card);
            settle();
        },
        suspend: function (slug, taskId, title, name, monogram) {
            var card = findConnected(slug);
            if (card) {
                dropCable(card, taskId);
                if (!card.cables.length) removeCard(card);
            }
            if (!findSuspended(slug, taskId)) addSuspended(slug, taskId, title, name, monogram);
            settle();
        },
        resume: function (slug, taskId, title, state, kind, name, monogram) {
            var hung = findSuspended(slug, taskId);
            if (hung) removeCard(hung);
            var card = findConnected(slug);
            if (!card) card = addConnected(slug, name, monogram);
            if (card) addCable(card, taskId, title, state, kind);
            settle();
        },
        drop: function (slug, taskId) {
            var hung = findSuspended(slug, taskId);
            if (hung) {
                removeCard(hung);
                settle();
                return;
            }
            var card = findConnected(slug);
            if (!card) return;
            dropCable(card, taskId);
            if (!card.cables.length) removeCard(card);
            settle();
        }
    };

    function layout(reset) {
        if (!cards.length) return;
        var m = metrics();
        if (m.width < 2 || m.hubRect.width < 2) return;
        rememberCable(m);
        var cols = sizeCards(m);
        if (reset) place(m, cols);
        else cards.forEach(function (card) { clampCard(m, card); });
        draw(m, reduced ? 0 : performance.now());
        pool.classList.add("is-ready");
    }

    function tick(now) {
        if (!cards.length) {
            window.requestAnimationFrame(tick);
            return;
        }
        var m = metrics();
        if (dragCard && pointer) {
            dragCard.cx = pointer.x - dragCard.ox;
            dragCard.cy = pointer.y - dragCard.oy;
            clampCard(m, dragCard);
        }
        var n;
        for (n = 0; n < 4; n++) separate(m);
        integrate(m);
        separate(m);
        draw(m, now || 0);
        window.requestAnimationFrame(tick);
    }

    function localPoint(event) {
        var m = metrics();
        return { x: event.clientX - m.left, y: event.clientY - m.top };
    }

    function watch(card) {
        var target = card.card;
        var armed = false;
        var moved = false;
        var suppressClick = false;
        var originX = 0;
        var originY = 0;

        target.addEventListener("pointerdown", function (event) {
            if (event.button !== undefined && event.button !== 0) return;
            if (event.ctrlKey || event.metaKey || event.altKey || event.shiftKey) return;
            armed = true;
            moved = false;
            suppressClick = false;
            originX = event.clientX;
            originY = event.clientY;
            card.dragging = false;
            card.vx = 0;
            card.vy = 0;
            if (target.setPointerCapture) target.setPointerCapture(event.pointerId);
            event.preventDefault();
        });
        target.addEventListener("pointermove", function (event) {
            if (!armed && !card.dragging) return;
            if (!card.dragging) {
                if (Math.hypot(event.clientX - originX, event.clientY - originY) < dragSlop) return;
                pointer = localPoint(event);
                card.ox = pointer.x - card.cx;
                card.oy = pointer.y - card.cy;
                card.dragging = true;
                moved = true;
                suppressClick = true;
                dragCard = card;
                target.classList.add("is-dragging");
            }
            pointer = localPoint(event);
        });
        function end(event) {
            if (!armed && !card.dragging) return;
            var open = event && event.type === "pointerup" && !moved;
            armed = false;
            moved = false;
            card.dragging = false;
            if (dragCard === card) dragCard = null;
            target.classList.remove("is-dragging");
            if (target.hasPointerCapture && event && target.hasPointerCapture(event.pointerId)) {
                target.releasePointerCapture(event.pointerId);
            }
            if (open) {
                suppressClick = true;
                var slug = target.getAttribute("data-slug");
                if (slug && window.TeskilatMerkez) window.TeskilatMerkez.openLive(slug, target.getAttribute("data-task-id"));
            } else if (event && event.type === "pointercancel") {
                suppressClick = false;
            }
        }
        target.addEventListener("pointerup", end);
        target.addEventListener("pointercancel", end);
        target.addEventListener("click", function (event) {
            if (event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
            if (event.button !== undefined && event.button !== 0) return;
            event.preventDefault();
            if (suppressClick) {
                suppressClick = false;
                return;
            }
            var slug = target.getAttribute("data-slug");
            if (slug && window.TeskilatMerkez) window.TeskilatMerkez.openLive(slug, target.getAttribute("data-task-id"));
        });
    }

    cards.forEach(watch);

    layout(true);
    window.requestAnimationFrame(tick);
    window.addEventListener("resize", function () { layout(false); });
})();
