const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");

class Element {
    constructor(id = "") {
        this.id = id; this.value = ""; this.textContent = ""; this.hidden = false;
        this.disabled = false; this.children = []; this.attributes = {}; this.listeners = {}; this.dataset = {};
        const classes = new Set();
        this.classList = {
            add: name => classes.add(name), remove: name => classes.delete(name),
            contains: name => classes.has(name),
            toggle: (name, force) => force ? classes.add(name) : classes.delete(name)
        };
    }
    addEventListener(name, fn) { (this.listeners[name] ||= []).push(fn); }
    focus() { this.focused = true; }
    select() { this.selected = true; }
    dispatch(name) { for (const fn of this.listeners[name] || []) fn({ preventDefault() {} }); }
    click() { if (!this.disabled) this.dispatch("click"); }
    setAttribute(name, value) { this.attributes[name] = value; }
    getAttribute(name) { return this.attributes[name] ?? null; }
    append(...children) { this.children.push(...children); }
    replaceChildren(...children) { this.children = children; }
}
class Storage {
    constructor(values = {}) { this.values = new Map(Object.entries(values)); }
    getItem(key) { return this.values.get(key) ?? null; }
    setItem(key, value) { this.values.set(key, String(value)); }
    removeItem(key) { this.values.delete(key); }
}
const settle = () => new Promise(resolve => setImmediate(resolve));
const fakeVoice = (name, lang) => ({ name, lang, voiceURI: name });
const key = voice => JSON.stringify([voice.voiceURI, voice.lang, voice.name]);

async function setup({ host = true, reduced = false, savedVoice = null, audioAvailable = true, speechAvailable = true, base = "https://example.test/", clipboard = true } = {}) {
    const ids = [
        "theme", "theme-message", "message", "game", "game-code", "copy-share", "voice",
        "voice-select", "voice-status", "tombola-sound", "tombola-sound-status", "tombola",
        "player-count", "current-ball", "saying", "winner", "host-controls", "draw", "presence-status", "connected-players",
        "join-controls", "player-controls", "history", "draw-count", "player-name", "mark-instructions",
        "card", "join-form", "name", "inspect-game-code", "participation-code", "copy-participation-code", "share-link-fallback",
        ...["host", "player"].flatMap(role => [
            `recovery-${role}`, `recovery-content-${role}`, `recovery-link-${role}`,
            `toggle-recovery-${role}`, `copy-recovery-${role}`
        ])
    ];
    const elements = Object.fromEntries(ids.map(id => [id, new Element(id)]));
    const numberCells = Array.from({ length: 75 }, (_, i) => {
        const cell = new Element(); cell.dataset.number = String(i + 1); return cell;
    });
    for (const role of ["host", "player"]) elements[`recovery-content-${role}`].hidden = true;
    const html = new Element("html"); html.dataset = {};
    const document = {
        documentElement: html, baseURI: base,
        getElementById: id => elements[id] || null,
        querySelector: () => ({ content: "csrf" }),
        querySelectorAll: () => numberCells,
        createElement: () => new Element()
    };
    const localStorage = new Storage(savedVoice ? { "bingo-voice": savedVoice } : {});
    const sessionStorage = new Storage({
        "recovery-ABCDEFGH-host": "https://example.test/#host-secret",
        "recovery-ABCDEFGH-player": "https://example.test/#player-secret"
    });
    const speech = {
        voices: [], listeners: {}, spoken: [], cancelled: 0,
        getVoices() { return this.voices; },
        addEventListener(name, fn) { this.listeners[name] = fn; },
        emit() { this.listeners.voiceschanged(); },
        speak(utterance) { this.spoken.push(utterance); },
        cancel() { this.cancelled++; }
    };
    let notes = 0;
    class AudioContext {
        constructor() { this.state = "suspended"; this.currentTime = 0; this.destination = {}; }
        async resume() { this.state = "running"; }
        createOscillator() {
            return { frequency: {}, connect() {}, start() { notes++; }, stop() {} };
        }
        createGain() {
            return { gain: { setValueAtTime() {}, exponentialRampToValueAtTime() {}, cancelScheduledValues() {} }, connect() {} };
        }
    }
    class Utterance { constructor(text) { this.text = text; } }
    let timerId = 0;
    const timers = new Map();
    const window = {
        speechSynthesis: speech, matchMedia: () => ({ matches: reduced }),
        setTimeout: (callback, delay) => { const id = ++timerId; timers.set(id, { callback, delay }); return id; },
        clearTimeout: id => timers.delete(id), setInterval() {}
    };
    if (!speechAvailable) delete window.speechSynthesis;
    const state = {
        code: "ABCDEFGH", isHost: host, player: { name: "Prueba", participationCode: "A".repeat(32), card: Array.from({ length: 25 }, (_, i) => i === 12 ? 0 : i + 1) },
        playerCount: 1, connectedPlayers: host ? [] : null, draws: [1], current: 1, saying: "Pura vida", winner: null, ended: false
    };
    const connection = {
        state: "Disconnected", handlers: {}, invocations: [],
        on(name, cb) { this.handlers[name] = cb; }, onreconnected(cb) { this.reconnected = cb; },
        onreconnecting(cb) { this.reconnecting = cb; }, onclose(cb) { this.closed = cb; },
        async start() { this.state = "Connected"; }, async stop() { this.state = "Disconnected"; this.closed?.(); },
        async invoke(name, code) { this.invocations.push([name, code]); }
    };
    class Builder { withUrl() { return this; } withAutomaticReconnect() { return this; } build() { return connection; } }
    const context = {
        document, window, localStorage, sessionStorage, navigator: clipboard ? { clipboard: { async writeText() {} } } : {},
        location: { search: "?code=ABCDEFGH", hash: "", pathname: "/Game" }, history: { replaceState() {} },
        URL, URLSearchParams, signalR: { HubConnectionBuilder: Builder },
        AudioContext: audioAvailable ? AudioContext : undefined,
        SpeechSynthesisUtterance: speechAvailable ? Utterance : undefined, speechSynthesis: speech,
        fetch: async () => ({ ok: true, status: 200, headers: { get: () => "application/json" }, json: async () => structuredClone(state) })
    };
    const script = fs.readFileSync(path.join(__dirname, "..", "wwwroot", "js", "app.js"), "utf8");
    vm.runInNewContext(script, context);
    await settle(); await settle();
    return {
        elements, html, localStorage, speech, state, numberCells, connection,
        get notes() { return notes; },
        async refresh() { connection.handlers.GameChanged(); await settle(); await settle(); },
        async reconnect() { await connection.reconnected(); await settle(); },
        runTimers(delay) {
            for (const [id, timer] of [...timers])
                if (timer.delay === delay) { timers.delete(id); timer.callback(); }
        }
    };
}

test("voces asíncronas priorizan es-CR y avisan si desaparece la selección", async () => {
    const ui = await setup();
    const { elements: e, speech, localStorage } = ui;
    assert.equal(e.voice.disabled, true);
    ui.runTimers(2000);
    assert.match(e["voice-status"].textContent, /No hay voces disponibles/);
    const mexico = fakeVoice("México", "es-MX"), costaRica = fakeVoice("Costa Rica", "es-CR");
    speech.voices = [mexico, costaRica]; speech.emit();
    assert.equal(e["voice-select"].value, key(costaRica));
    e["voice-select"].value = key(mexico); e["voice-select"].dispatch("change");
    assert.equal(localStorage.getItem("bingo-voice"), key(mexico));
    e.voice.click();
    assert.equal(e.voice.getAttribute("aria-pressed"), "true");
    speech.voices = [costaRica]; speech.emit();
    assert.equal(e.voice.disabled, true);
    assert.equal(e.voice.getAttribute("aria-pressed"), "false");
    assert.match(e["voice-status"].textContent, /ya no está disponible/);
    speech.voices = [mexico, costaRica]; speech.emit();
    assert.equal(e["voice-select"].value, key(mexico));
    assert.equal(e.voice.getAttribute("aria-pressed"), "false");
});

test("el moderador ve cartones conectados y enlaces de consulta bajo la subruta", async () => {
    const ui = await setup({ base: "http://example.test/BingoTico/" });
    ui.state.connectedPlayers = [{ name: "<María>", participationCode: "B".repeat(32) }];
    await ui.refresh();
    const row = ui.elements["connected-players"].children[0];
    assert.equal(row.children[0].textContent, "<María>");
    assert.equal(row.children[1].textContent, "B".repeat(32));
    assert.equal(row.children[2].href, `http://example.test/BingoTico/InspectCard?code=ABCDEFGH&player=${"B".repeat(32)}`);
    assert.deepEqual(ui.connection.invocations.map(call => call[0]), ["JoinGame", "RegisterPlayer"]);
    ui.connection.reconnecting();
    assert.equal(ui.elements["connected-players"].children.length, 0);
    assert.match(ui.elements["presence-status"].textContent, /Sin conexión/);
    await ui.reconnect();
    assert.equal(ui.elements["connected-players"].children.length, 1);
    ui.state.isHost = false; ui.state.connectedPlayers = null;
    await ui.refresh();
    assert.equal(ui.elements["connected-players"].children.length, 0);
});

test("enlaces privados colapsados, tema persistente y cartón del anfitrión", async () => {
    const ui = await setup();
    const e = ui.elements;
    for (const role of ["host", "player"]) {
        assert.equal(e[`recovery-content-${role}`].hidden, true);
        assert.equal(e[`recovery-link-${role}`].value, "");
        e[`toggle-recovery-${role}`].click();
        assert.equal(e[`recovery-content-${role}`].hidden, false);
        assert.ok(e[`recovery-link-${role}`].value);
        e[`toggle-recovery-${role}`].click();
        assert.equal(e[`recovery-content-${role}`].hidden, true);
        assert.equal(e[`recovery-link-${role}`].value, "");
    }
    e.theme.value = "christmas"; e.theme.dispatch("change");
    assert.equal(ui.html.dataset.theme, "christmas");
    assert.equal(ui.localStorage.getItem("bingo-theme"), "christmas");
    assert.equal(e["participation-code"].value, "A".repeat(32));
    assert.equal(e["inspect-game-code"].value, "ABCDEFGH");
    const marked = e.card.children.find(item => item.textContent === "1");
    assert.equal(marked.getAttribute("aria-pressed"), "true");
    assert.equal(marked.getAttribute("aria-disabled"), "true");
    marked.click();
    assert.equal(marked.getAttribute("aria-pressed"), "true");
});

test("tómbola retrasa anuncio y marca, con sonido solo tras activación", async () => {
    const ui = await setup();
    const e = ui.elements;
    ui.speech.voices = [fakeVoice("Costa Rica", "es-CR")]; ui.speech.emit();
    e.voice.click(); e["tombola-sound"].click(); await settle();
    ui.state.draws.push(2); ui.state.current = 2;
    await ui.refresh();
    assert.equal(e.tombola.classList.contains("spinning"), true);
    assert.equal(e["current-ball"].textContent, "?");
    assert.equal(e.card.children.find(item => item.textContent === "2").getAttribute("aria-pressed"), "false");
    assert.equal(ui.numberCells[1].classList.contains("drawn"), false);
    assert.equal(ui.notes, 6);
    assert.equal(ui.speech.spoken.length, 0);
    ui.runTimers(1200);
    assert.equal(e.tombola.classList.contains("spinning"), false);
    assert.equal(e["current-ball"].textContent, "B-2");
    assert.equal(e.card.children.find(item => item.textContent === "2").getAttribute("aria-pressed"), "true");
    assert.equal(ui.numberCells[1].classList.contains("drawn"), true);
    assert.equal(ui.speech.spoken.length, 1);
    assert.equal(ui.speech.spoken[0].voice.lang, "es-CR");
});

test("movimiento reducido no retrasa la bola y participantes marcan manualmente", async () => {
    const ui = await setup({ host: false, reduced: true });
    const e = ui.elements;
    assert.equal(e.card.children.find(item => item.textContent === "1").getAttribute("aria-pressed"), "false");
    ui.state.draws.push(2); ui.state.current = 2;
    await ui.refresh();
    assert.equal(e.tombola.classList.contains("spinning"), false);
    assert.equal(e["current-ball"].textContent, "B-2");
    assert.equal(ui.notes, 0);
    assert.equal(e.card.children.find(item => item.textContent === "2").getAttribute("aria-pressed"), "false");
    e.card.children.find(item => item.textContent === "2").click();
    assert.equal(e.card.children.find(item => item.textContent === "2").getAttribute("aria-pressed"), "true");
});

test("una voz guardada ausente no se sustituye silenciosamente", async () => {
    const missing = fakeVoice("Ausente", "es-CR");
    const ui = await setup({ savedVoice: key(missing) });
    ui.speech.voices = [fakeVoice("Otra", "es-ES")]; ui.speech.emit();
    assert.equal(ui.elements.voice.disabled, true);
    assert.equal(ui.elements["voice-select"].value, "");
    assert.match(ui.elements["voice-status"].textContent, /ya no está disponible/);
});

test("en HTTP sin portapapeles permite copiar enlaces de la subaplicación manualmente", async () => {
    const ui = await setup({ base: "http://example.test/BingoTico/", clipboard: false });
    const e = ui.elements;
    e["copy-share"].click();
    await settle();
    assert.equal(e["share-link-fallback"].value, "http://example.test/BingoTico/Game?code=ABCDEFGH");
    assert.equal(e["share-link-fallback"].hidden, false);
    assert.equal(e["share-link-fallback"].selected, true);
    e["copy-participation-code"].click();
    await settle();
    assert.equal(e["participation-code"].selected, true);
});

test("informa cuando el navegador no ofrece voz o audio", async () => {
    const ui = await setup({ audioAvailable: false, speechAvailable: false });
    assert.equal(ui.elements.voice.disabled, true);
    assert.match(ui.elements["voice-status"].textContent, /no admite lectura de voz/);
    assert.equal(ui.elements["tombola-sound"].disabled, true);
    assert.match(ui.elements["tombola-sound-status"].textContent, /no admite sonido/);
});

test("tablero y orden muestran todas las bolas sorteadas, incluso al reconectar", async () => {
    const ui = await setup({ reduced: true });
    assert.equal(ui.numberCells.length, 75);
    assert.equal(ui.numberCells[0].classList.contains("drawn"), true);
    assert.equal(ui.numberCells[74].classList.contains("drawn"), false);
    assert.equal(ui.numberCells[0].getAttribute("aria-label"), "B-1: sorteado");
    assert.equal(ui.numberCells[74].getAttribute("aria-label"), "O-75: pendiente");
    ui.state.draws = Array.from({ length: 75 }, (_, i) => 75 - i);
    ui.state.current = 1;
    await ui.refresh();
    assert.equal(ui.elements["draw-count"].textContent, "75 de 75 bolas sorteadas");
    assert.ok(ui.numberCells.every(cell => cell.classList.contains("drawn")));
    assert.equal(ui.elements.history.children.length, 75);
    assert.equal(ui.elements.history.children[0].textContent, "O-75");
    assert.equal(ui.elements.history.children[74].textContent, "B-1");
});

test("consulta de cartón es de solo lectura y actualiza las bolas al recibir cambios", async () => {
    const ids = ["theme", "theme-message", "message", "inspect-card", "inspect-player-name", "inspect-grid"];
    const elements = Object.fromEntries(ids.map(id => [id, new Element(id)]));
    const html = new Element(); html.dataset = {};
    let draws = [1], denied = false;
    const card = Array.from({ length: 25 }, (_, i) => i === 12 ? 0 : i + 1);
    const connection = { state: "Connected", handlers: {}, on(name, fn) { this.handlers[name] = fn; }, onreconnected() {}, async start() {}, async invoke() {} };
    class Builder { withUrl() { return this; } withAutomaticReconnect() { return this; } build() { return connection; } }
    const context = {
        document: {
            documentElement: html, baseURI: "https://example.test/",
            getElementById: id => elements[id] || null,
            querySelector: () => ({ content: "csrf" }),
            createElement: () => new Element()
        },
        window: { setInterval() {} },
        localStorage: new Storage(),
        location: { search: `?code=ABCDEFGH&player=${"a".repeat(32)}` },
        URL, URLSearchParams, signalR: { HubConnectionBuilder: Builder },
        fetch: async () => denied
            ? { ok: false, status: 403, headers: { get: () => "application/json" }, json: async () => ({ error: "Solo el anfitrión" }) }
            : { ok: true, status: 200, headers: { get: () => "application/json" }, json: async () => ({ name: "Ana", card, draws }) }
    };
    vm.runInNewContext(fs.readFileSync(path.join(__dirname, "..", "wwwroot", "js", "app.js"), "utf8"), context);
    await settle(); await settle();
    assert.equal(elements["inspect-player-name"].textContent, "Ana");
    assert.equal(elements["inspect-grid"].children.length, 30);
    assert.equal(elements["inspect-grid"].children[5].className, "card-cell marked");
    assert.equal(elements["inspect-grid"].children[6].className, "card-cell");
    assert.equal(elements["inspect-grid"].children[5].listeners.click, undefined);
    draws = [1, 2];
    connection.handlers.GameChanged(); await settle(); await settle();
    assert.equal(elements["inspect-grid"].children[6].className, "card-cell marked");
    denied = true;
    connection.handlers.GameChanged(); await settle(); await settle();
    assert.equal(elements["inspect-grid"].children.length, 0);
    assert.equal(elements["inspect-player-name"].textContent, "");
    assert.match(elements.message.textContent, /Solo el anfitrión/);
});
