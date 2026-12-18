(function () {
    var pool = document.getElementById("teskilat-pool");
    var hubEl = document.getElementById("teskilat-hub");
    var svg = document.getElementById("teskilat-wires");
    if (!pool || !hubEl || !svg) return;

    var nodes = Array.prototype.slice.call(pool.querySelectorAll(".teskilat-board__node"));

    var reduced = window.matchMedia("(prefers-reduced-motion: reduce)").matches;
    var gap = 10;
    var pad = 14;
    var colors = { verildi: "#94A3B8", suruyor: "#D97706", bitti: "#1f7a3f" };
    var cableMax = 0;
    var cards = nodes.map(function (node, index) {
        return {
            node: node,
            card: node.querySelector(".teskilat-board__node-card") || node,
            cables: Array.prototype.slice.call(node.querySelectorAll(".teskilat-board__cable")).map(function (el, cableIndex) {
                var kind = "verildi";
                if (el.classList.contains("teskilat-board__cable--suruyor")) kind = "suruyor";
                else if (el.classList.contains("teskilat-board__cable--bitti")) kind = "bitti";
                var paths = makePaths(kind);
                return { el: el, index: cableIndex, glow: paths.glow, flow: paths.flow, hit: paths.hit };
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
    var drawFrame = 0;

    function makePaths(kind) {
        var ns = "http://www.w3.org/2000/svg";
        var glow = document.createElementNS(ns, "path");
        var flow = document.createElementNS(ns, "path");
        var hit = document.createElementNS(ns, "path");
        var color = colors[kind] || colors.verildi;
        glow.setAttribute("class", "teskilat-wire teskilat-wire--glow");
        flow.setAttribute("class", "teskilat-wire teskilat-wire--flow");
        hit.setAttribute("class", "teskilat-wire teskilat-wire--hit");
        glow.setAttribute("stroke", color);
        flow.setAttribute("stroke", color);
        hit.setAttribute("stroke", "transparent");
        hit.setAttribute("stroke-width", "14");
        hit.setAttribute("fill", "none");
        svg.appendChild(glow);
        svg.appendChild(flow);
        svg.appendChild(hit);
        return { glow: glow, flow: flow, hit: hit };
    }

    function removePaths(cable) {
        if (cable.glow && cable.glow.parentNode) cable.glow.parentNode.removeChild(cable.glow);
        if (cable.flow && cable.flow.parentNode) cable.flow.parentNode.removeChild(cable.flow);
        if (cable.hit && cable.hit.parentNode) cable.hit.parentNode.removeChild(cable.hit);
    }

    function scheduleDraw() {
        if (drawFrame) return;
        drawFrame = window.requestAnimationFrame(function () {
            drawFrame = 0;
            draw();
        });
    }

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

    function drawLegacyUnused() { }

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
            removePaths(cable);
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
        el.className = "teskilat-board__cable teskilat-board__cable--" + kind + " pano-pill";
        el.setAttribute("data-task-id", id);
        el.setAttribute("data-slug", card.card.getAttribute("data-slug") || "");
        el.setAttribute("data-card", "bagli");
        var badge = document.createElement("span");
        badge.className = "pano-pill__badge";
        badge.setAttribute("aria-hidden", "true");
        badge.textContent = siblingText(el.getAttribute("data-slug"), ".teskilat-board__logo", "");
        var nameEl = document.createElement("span");
        nameEl.className = "pano-pill__name";
        nameEl.textContent = siblingText(el.getAttribute("data-slug"), ".teskilat-board__node-name", "");
        var sep = document.createElement("span");
        sep.className = "pano-pill__sep";
        sep.setAttribute("aria-hidden", "true");
        var titleEl = document.createElement("span");
        titleEl.className = "teskilat-board__cable-title";
        titleEl.textContent = title || "";
        var stateEl = document.createElement("span");
        stateEl.className = "teskilat-board__cable-state";
        stateEl.textContent = state || "";
        el.appendChild(badge);
        el.appendChild(nameEl);
        el.appendChild(sep);
        el.appendChild(titleEl);
        el.appendChild(stateEl);
        bindCable(el);
        card.node.insertBefore(el, card.card);
        var paths = makePaths(kind);
        var cable = { el: el, index: card.cables.length, glow: paths.glow, flow: paths.flow, hit: paths.hit };
        card.cables.push(cable);
        bindWire(cable);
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
        card.cables.forEach(removePaths);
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
                var paths = makePaths(kind);
                return { el: el, index: cableIndex, glow: paths.glow, flow: paths.flow, hit: paths.hit };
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
        link.className = "teskilat-board__node-card teskilat-board__node-card--askida pano-pill";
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
        logo.className = "teskilat-board__logo teskilat-board__logo--card pano-pill__badge";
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
        var adopted = adopt(li);
        if (adopted) bindCable(adopted.card);
        return adopted;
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

    function stageEl() {
        return document.getElementById("teskilat-stage") || pool;
    }

    function stylePath(cable) {
        var suruyor = cable.el.classList.contains("teskilat-board__cable--suruyor");
        var late = cable.el.classList.contains("is-late");
        var hot = cable.el.classList.contains("is-hot");
        var color = late ? "#b42318" : (suruyor ? colors.suruyor : colors.verildi);
        cable.flow.setAttribute("stroke", color);
        cable.flow.setAttribute("stroke-width", hot ? "3" : (suruyor || late ? "2" : "1.5"));
        cable.flow.setAttribute("fill", "none");
        cable.flow.setAttribute("data-task-id", cable.el.getAttribute("data-task-id") || "");
        if (suruyor && !late) {
            cable.flow.setAttribute("stroke-dasharray", "7 11");
            cable.flow.classList.add("is-flowing");
        } else {
            cable.flow.classList.remove("is-flowing");
            cable.flow.setAttribute("stroke-dasharray", late ? "3 4" : "5 5");
        }
        if (hot) cable.flow.classList.add("is-hot");
        else cable.flow.classList.remove("is-hot");
        cable.glow.setAttribute("stroke", "none");
    }

    function draw() {
        var stage = stageEl();
        if (!stage) return;
        var stageRect = stage.getBoundingClientRect();
        var width = stage.clientWidth;
        var height = stage.clientHeight;
        if (width < 2 || height < 2) return;
        svg.setAttribute("viewBox", "0 0 " + width + " " + height);
        svg.style.width = width + "px";
        svg.style.height = height + "px";
        var hubRect = hubEl.getBoundingClientRect();
        var x1 = hubRect.left + hubRect.width / 2 - stageRect.left;
        var y1 = hubRect.bottom - stageRect.top;
        cards.forEach(function (card) {
            card.cables.forEach(function (cable) {
                var rect = cable.el.getBoundingClientRect();
                if (rect.width < 2) return;
                var left = rect.left - stageRect.left;
                var top = rect.top - stageRect.top;
                var center = left + rect.width / 2;
                var x2 = center;
                var y2 = top;
                if (top + 8 < y1) {
                    x2 = center < x1 ? left + rect.width : left;
                    y2 = top + rect.height / 2;
                } else if (center < x1 - 24) {
                    x2 = left + rect.width - 16;
                } else if (center > x1 + 24) {
                    x2 = left + 16;
                }
                var hook = Math.min(28, Math.max(16, y2 - y1 - 10));
                var d = "M " + x1.toFixed(1) + " " + y1.toFixed(1)
                    + " C " + x1.toFixed(1) + " " + (y2 - hook).toFixed(1)
                    + ", " + x2.toFixed(1) + " " + (y2 - hook).toFixed(1)
                    + ", " + x2.toFixed(1) + " " + y2.toFixed(1);
                stylePath(cable);
                cable.flow.setAttribute("d", d);
                cable.glow.setAttribute("d", d);
                if (cable.hit) cable.hit.setAttribute("d", d);
            });
        });
        pool.classList.add("is-ready");
    }

    function layout() {
        draw();
    }

    function readShift(el) {
        var value = el.style.transform || "";
        var match = /translate\(([-\d.]+)px,\s*([-\d.]+)px\)/.exec(value);
        if (!match) return { x: 0, y: 0 };
        return { x: parseFloat(match[1]) || 0, y: parseFloat(match[2]) || 0 };
    }

    function setHot(el, on) {
        var stage = stageEl();
        Array.prototype.forEach.call(document.querySelectorAll(".pano-pill.is-hot, .teskilat-board__cable.is-hot"), function (node) {
            node.classList.remove("is-hot");
        });
        if (!on || !stage) {
            if (stage) stage.classList.remove("is-hot");
            draw();
            return;
        }
        stage.classList.add("is-hot");
        el.classList.add("is-hot");
        draw();
    }

    function placeWithinBoard(el, x, y) {
        el.style.transform = "translate(" + x + "px, " + y + "px)";
        var catalog = document.querySelector(".teskilat-board__catalog");
        if (!catalog) return;
        var limit = catalog.getBoundingClientRect().top - 16;
        var rect = el.getBoundingClientRect();
        if (rect.bottom > limit) {
            y -= rect.bottom - limit;
            el.style.transform = "translate(" + x + "px, " + y + "px)";
        }
    }

    function bindCable(el) {
        if (!el || el.getAttribute("data-bound") === "1") return;
        el.setAttribute("data-bound", "1");
        var armed = false;
        var moved = false;
        var originX = 0;
        var originY = 0;
        var baseX = 0;
        var baseY = 0;
        el.addEventListener("pointerdown", function (event) {
            if (event.button !== undefined && event.button !== 0) return;
            if (event.ctrlKey || event.metaKey || event.altKey || event.shiftKey) return;
            armed = true;
            moved = false;
            originX = event.clientX;
            originY = event.clientY;
            var shift = readShift(el);
            baseX = shift.x;
            baseY = shift.y;
            if (el.setPointerCapture) el.setPointerCapture(event.pointerId);
        });
        el.addEventListener("pointermove", function (event) {
            if (!armed) return;
            var dx = event.clientX - originX;
            var dy = event.clientY - originY;
            if (!moved && Math.hypot(dx, dy) < dragSlop) return;
            moved = true;
            el.classList.add("is-dragging");
            placeWithinBoard(el, baseX + dx, baseY + dy);
            scheduleDraw();
        });
        function finish(event) {
            if (!armed) return;
            var open = event && event.type === "pointerup" && !moved;
            armed = false;
            el.classList.remove("is-dragging");
            if (el.hasPointerCapture && event && el.hasPointerCapture(event.pointerId)) el.releasePointerCapture(event.pointerId);
            if (open) {
                var slug = el.getAttribute("data-slug");
                if (slug && window.TeskilatMerkez) window.TeskilatMerkez.openLive(slug, el.getAttribute("data-task-id"));
            } else draw();
        }
        el.addEventListener("pointerup", finish);
        el.addEventListener("pointercancel", finish);
        el.addEventListener("pointerenter", function () { setHot(el, true); });
        el.addEventListener("pointerleave", function (event) {
            if (event.relatedTarget && event.relatedTarget.getAttribute && event.relatedTarget.getAttribute("data-task-id") === el.getAttribute("data-task-id") && event.relatedTarget.classList.contains("teskilat-wire--hit")) return;
            if (!el.classList.contains("is-dragging")) setHot(el, false);
        });
    }

    function bindWire(cable) {
        if (!cable.hit || cable.hit.getAttribute("data-bound") === "1") return;
        cable.hit.setAttribute("data-bound", "1");
        cable.hit.setAttribute("data-task-id", cable.el.getAttribute("data-task-id") || "");
        cable.hit.addEventListener("pointerenter", function () { setHot(cable.el, true); });
        cable.hit.addEventListener("pointerleave", function (event) {
            if (event.relatedTarget === cable.el || (cable.el.contains && cable.el.contains(event.relatedTarget))) return;
            if (!cable.el.classList.contains("is-dragging")) setHot(cable.el, false);
        });
    }

    window.TeskilatPool.setKind = function (taskId, kind) {
        var id = String(taskId);
        var label = kind === "suruyor" ? "Sürüyor" : "Verildi";
        cards.forEach(function (card) {
            card.cables.forEach(function (cable) {
                if (cable.el.getAttribute("data-task-id") !== id) return;
                cable.el.classList.remove("teskilat-board__cable--verildi", "teskilat-board__cable--suruyor", "teskilat-board__cable--bitti");
                cable.el.classList.add("teskilat-board__cable--" + kind);
                var state = cable.el.querySelector(".teskilat-board__cable-state");
                if (state) state.textContent = label;
                paintCard(card);
                stylePath(cable);
            });
        });
        draw();
    };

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
    cards.forEach(function (card) {
        card.cables.forEach(function (cable) {
            bindCable(cable.el);
            bindWire(cable);
        });
        if (card.card.getAttribute("data-card") === "askida") bindCable(card.card);
    });

    layout();
    var stage = stageEl();
    if (stage && window.ResizeObserver) new ResizeObserver(function () { scheduleDraw(); }).observe(stage);
    window.addEventListener("resize", function () { scheduleDraw(); });
})();
