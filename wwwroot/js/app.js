"use strict";
function element(id) {
    const result = document.getElementById(id);
    if (!result)
        throw new Error(`Elemento ausente: ${id}`);
    return result;
}
const themeMessage = element("theme-message");
const message = document.getElementById("message") || themeMessage;
const csrf = document.querySelector('meta[name="csrf-token"]').content;
const base = document.baseURI;
function gameUrl(code) {
    const url = new URL("Game", base);
    url.searchParams.set("code", code);
    return url;
}
function ball(number) { return `${"BINGO"[Math.floor((number - 1) / 15)]}-${number}`; }
async function request(path, method = "GET", data) {
    const response = await fetch(new URL(path, base), {
        method, credentials: "same-origin", cache: "no-store",
        headers: { "Content-Type": "application/json", "X-CSRF-TOKEN": csrf },
        body: data ? JSON.stringify(data) : undefined
    });
    if (!response.ok) {
        let error = `Error ${response.status}. Intentá de nuevo.`;
        if (response.headers.get("content-type")?.includes("application/json")) {
            const body = await response.json();
            if (body.error)
                error = body.error;
        }
        throw new Error(error);
    }
    return response.status === 200 && response.headers.get("content-type")?.includes("application/json")
        ? await response.json() : undefined;
}
function showError(error) { message.textContent = error instanceof Error ? error.message : "Ocurrió un error."; }
const themePicker = element("theme");
function setTheme(value) {
    const theme = value === "dark" || value === "christmas" ? value : "light";
    document.documentElement.dataset.theme = theme;
    themePicker.value = theme;
}
try {
    setTheme(localStorage.getItem("bingo-theme") || "light");
}
catch {
    setTheme("light");
    themeMessage.textContent = "No se pudo cargar el tema guardado.";
}
themePicker.addEventListener("change", () => {
    setTheme(themePicker.value);
    try {
        localStorage.setItem("bingo-theme", themePicker.value);
        themeMessage.textContent = "";
    }
    catch {
        themeMessage.textContent = "No se pudo guardar el tema en este navegador.";
    }
});
function storeCredential(c) {
    const url = gameUrl(c.code);
    url.hash = new URLSearchParams({ role: c.role, token: c.token }).toString();
    sessionStorage.setItem(`recovery-${c.code}-${c.role}`, url.toString());
}
const gameElement = document.getElementById("game");
const createButton = document.getElementById("create");
if (!gameElement && createButton) {
    createButton.addEventListener("click", async () => {
        try {
            const credential = await request("api/games", "POST");
            storeCredential(credential);
            location.href = gameUrl(credential.code).toString();
        }
        catch (error) {
            showError(error);
        }
    });
    element("open-game").addEventListener("submit", event => {
        event.preventDefault();
        location.href = gameUrl(element("code").value.trim().toUpperCase()).toString();
    });
}
else if (gameElement) {
    const code = (new URLSearchParams(location.search).get("code") || "").trim().toUpperCase();
    const path = `api/games/${encodeURIComponent(code)}`;
    const marks = new Set();
    let voice = false;
    let selectedVoice = null;
    let lastDrawCount = null;
    let latest = null;
    let refreshing = false;
    let refreshAgain = false;
    let revealTimer = null;
    let presenceOnline = false;
    const connection = new signalR.HubConnectionBuilder()
        .withUrl(new URL("bingoHub", base).toString()).withAutomaticReconnect().build();
    element("game-code").textContent = code;
    element("inspect-game-code").value = code;
    function showRecovery(role, authorized) {
        const link = sessionStorage.getItem(`recovery-${code}-${role}`);
        const panel = element(`recovery-${role}`);
        panel.hidden = !authorized || !link;
        if (panel.hidden) {
            element(`recovery-content-${role}`).hidden = true;
            element(`recovery-link-${role}`).value = "";
            const toggle = element(`toggle-recovery-${role}`);
            toggle.setAttribute("aria-expanded", "false");
            toggle.textContent = `Mostrar enlace de ${role === "host" ? "anfitrión" : "participante"}`;
        }
    }
    async function copy(value, input) {
        try {
            await navigator.clipboard.writeText(value);
            message.textContent = "Enlace copiado.";
        }
        catch {
            if (input) {
                input.focus();
                input.select();
                message.textContent = "No se pudo copiar. El texto está seleccionado para copiarlo manualmente.";
            }
            else {
                const fallback = element("share-link-fallback");
                fallback.value = value;
                fallback.hidden = false;
                fallback.focus();
                fallback.select();
                message.textContent = "No se pudo copiar. El enlace está seleccionado para copiarlo manualmente.";
            }
        }
    }
    element("copy-share").addEventListener("click", () => void copy(gameUrl(code).toString()));
    element("copy-participation-code").addEventListener("click", () => void copy(element("participation-code").value, element("participation-code")));
    for (const role of ["host", "player"]) {
        element(`toggle-recovery-${role}`).addEventListener("click", () => {
            const content = element(`recovery-content-${role}`);
            const input = element(`recovery-link-${role}`);
            const toggle = element(`toggle-recovery-${role}`);
            const opening = content.hidden;
            input.value = opening ? sessionStorage.getItem(`recovery-${code}-${role}`) || "" : "";
            content.hidden = !opening;
            toggle.setAttribute("aria-expanded", String(opening));
            toggle.textContent = `${opening ? "Ocultar" : "Mostrar"} enlace de ${role === "host" ? "anfitrión" : "participante"}`;
        });
        element(`copy-recovery-${role}`).addEventListener("click", () => void copy(element(`recovery-link-${role}`).value, element(`recovery-link-${role}`)));
    }
    const voiceButton = element("voice");
    const voiceSelect = element("voice-select");
    const voiceStatus = element("voice-status");
    const voiceKey = (item) => JSON.stringify([item.voiceURI, item.lang, item.name]);
    let selectedVoiceKey = null;
    let voiceStorageError = "";
    try {
        selectedVoiceKey = localStorage.getItem("bingo-voice");
    }
    catch {
        voiceStorageError = " No se pudo leer la voz guardada.";
    }
    let voiceWasChosen = !!selectedVoiceKey;
    let voiceSearchPending = true;
    let availableVoices = [];
    function updateVoiceButton() {
        voiceButton.disabled = selectedVoice === null;
        voiceButton.textContent = voice ? "Desactivar voz" : "Activar voz";
        voiceButton.setAttribute("aria-pressed", String(voice));
    }
    function voicePriority(item) {
        const lang = item.lang.toLowerCase();
        return lang === "es-cr" || lang.startsWith("es-cr-") ? 0 : lang === "es" || lang.startsWith("es-") ? 1 : 2;
    }
    function updateVoices() {
        availableVoices = window.speechSynthesis.getVoices().slice()
            .sort((a, b) => voicePriority(a) - voicePriority(b) || a.name.localeCompare(b.name));
        if (!voiceWasChosen && availableVoices.length) {
            if (selectedVoiceKey && !availableVoices.some(item => voiceKey(item) === selectedVoiceKey))
                voiceWasChosen = true;
            else
                selectedVoiceKey = voiceKey(availableVoices[0]);
        }
        selectedVoice = availableVoices.find(item => voiceKey(item) === selectedVoiceKey) || null;
        if (!selectedVoice && voice) {
            voice = false;
            window.speechSynthesis.cancel();
        }
        voiceSelect.replaceChildren();
        if (!selectedVoice) {
            const placeholder = document.createElement("option");
            placeholder.value = "";
            placeholder.textContent = availableVoices.length ? "Elegí una voz" : "Sin voces disponibles";
            voiceSelect.append(placeholder);
        }
        for (const item of availableVoices) {
            const option = document.createElement("option");
            option.value = voiceKey(item);
            option.textContent = `${item.name} (${item.lang || "idioma desconocido"})`;
            voiceSelect.append(option);
        }
        voiceSelect.value = selectedVoice ? voiceKey(selectedVoice) : "";
        voiceSelect.disabled = availableVoices.length === 0;
        if (!availableVoices.length) {
            voiceStatus.textContent = (voiceSearchPending
                ? "Buscando voces disponibles…"
                : "No hay voces disponibles. Revisá las voces instaladas en este dispositivo.")
                + (selectedVoiceKey ? " La voz elegida no está disponible." : "") + voiceStorageError;
        }
        else if (!selectedVoice) {
            voiceStatus.textContent = "La voz elegida ya no está disponible. Elegí otra voz." + voiceStorageError;
        }
        else {
            voiceStatus.textContent = (availableVoices.some(item => voicePriority(item) === 0)
                ? "Hay voces identificadas como español de Costa Rica (es-CR)."
                : "No se encontró una voz identificada como español de Costa Rica (es-CR).")
                + " El acento depende del dispositivo." + voiceStorageError;
        }
        updateVoiceButton();
    }
    if ("speechSynthesis" in window && typeof SpeechSynthesisUtterance !== "undefined") {
        window.speechSynthesis.addEventListener("voiceschanged", updateVoices);
        updateVoices();
        window.setTimeout(() => { voiceSearchPending = false; updateVoices(); }, 2000);
        voiceSelect.addEventListener("change", () => {
            selectedVoiceKey = voiceSelect.value || null;
            voiceWasChosen = selectedVoiceKey !== null;
            try {
                if (selectedVoiceKey)
                    localStorage.setItem("bingo-voice", selectedVoiceKey);
                else
                    localStorage.removeItem("bingo-voice");
                voiceStorageError = "";
            }
            catch {
                voiceStorageError = " No se pudo guardar la voz en este navegador.";
            }
            updateVoices();
        });
        voiceButton.addEventListener("click", () => {
            voice = !voice;
            if (!voice)
                window.speechSynthesis.cancel();
            updateVoiceButton();
        });
    }
    else {
        voiceStatus.textContent = "Este navegador no admite lectura de voz.";
        updateVoiceButton();
    }
    const soundButton = element("tombola-sound");
    const soundStatus = element("tombola-sound-status");
    let audioContext = null;
    let soundEnabled = false;
    let tombolaGains = [];
    function silenceTombola() {
        if (!audioContext)
            return;
        for (const gain of tombolaGains) {
            gain.gain.cancelScheduledValues(audioContext.currentTime);
            gain.gain.setValueAtTime(0, audioContext.currentTime);
        }
        tombolaGains = [];
    }
    function updateSoundButton() {
        soundButton.textContent = soundEnabled ? "Desactivar sonido de tómbola" : "Activar sonido de tómbola";
        soundButton.setAttribute("aria-pressed", String(soundEnabled));
    }
    if (typeof AudioContext === "undefined") {
        soundButton.disabled = true;
        soundStatus.textContent = "Este navegador no admite sonido de tómbola.";
    }
    else {
        soundButton.addEventListener("click", async () => {
            if (soundEnabled) {
                soundEnabled = false;
                soundStatus.textContent = "";
                updateSoundButton();
                return;
            }
            try {
                audioContext || (audioContext = new AudioContext());
                await audioContext.resume();
                if (audioContext.state !== "running")
                    throw new Error("Audio bloqueado.");
                soundEnabled = true;
                soundStatus.textContent = "";
            }
            catch {
                soundStatus.textContent = "No se pudo activar el sonido. Revisá los permisos del navegador.";
            }
            updateSoundButton();
        });
    }
    function playTombolaSound() {
        if (!soundEnabled || !audioContext)
            return;
        silenceTombola();
        if ("speechSynthesis" in window)
            window.speechSynthesis.cancel();
        if (audioContext.state !== "running") {
            soundEnabled = false;
            updateSoundButton();
            soundStatus.textContent = "El audio está bloqueado. Activá el sonido otra vez.";
            return;
        }
        try {
            for (let i = 0; i < 6; i++) {
                const start = audioContext.currentTime + i * .1;
                const oscillator = audioContext.createOscillator();
                const gain = audioContext.createGain();
                tombolaGains.push(gain);
                oscillator.type = "triangle";
                oscillator.frequency.value = 420 + (i % 3) * 100;
                gain.gain.setValueAtTime(.035, start);
                gain.gain.exponentialRampToValueAtTime(.001, start + .07);
                oscillator.connect(gain);
                gain.connect(audioContext.destination);
                oscillator.start(start);
                oscillator.stop(start + .07);
            }
        }
        catch {
            soundEnabled = false;
            updateSoundButton();
            soundStatus.textContent = "No se pudo reproducir el sonido de tómbola.";
        }
    }
    function announce(state) {
        silenceTombola();
        if (voice && selectedVoice) {
            const utterance = new SpeechSynthesisUtterance(`${ball(state.current)}. ${state.saying}`);
            utterance.voice = selectedVoice;
            utterance.lang = selectedVoice.lang || "es-CR";
            speechSynthesis.speak(utterance);
        }
    }
    function render(state) {
        latest = state;
        const newDraw = lastDrawCount !== null && state.draws.length > lastDrawCount;
        if (newDraw) {
            if (revealTimer !== null)
                window.clearTimeout(revealTimer);
            playTombolaSound();
            const reducedMotion = window.matchMedia("(prefers-reduced-motion: reduce)").matches;
            if (reducedMotion) {
                revealTimer = null;
                element("tombola").classList.remove("spinning");
                announce(state);
            }
            else {
                element("tombola").classList.add("spinning");
                revealTimer = window.setTimeout(() => {
                    revealTimer = null;
                    element("tombola").classList.remove("spinning");
                    if (latest) {
                        render(latest);
                        announce(latest);
                    }
                }, 1200);
            }
        }
        lastDrawCount = state.draws.length;
        const revealing = revealTimer !== null;
        const displayedDraws = revealing ? state.draws.slice(0, -1) : state.draws;
        element("player-count").textContent = `${state.playerCount} participante(s)`;
        element("current-ball").textContent = revealing ? "?" : state.current ? ball(state.current) : "—";
        element("saying").textContent = revealing ? "Girando la tómbola…" : state.saying;
        element("winner").textContent = state.ended ? `¡Bingo! Ganó ${state.winner}.` : "";
        element("host-controls").hidden = !state.isHost;
        const connectedList = element("connected-players");
        const presenceStatus = element("presence-status");
        const players = state.isHost && presenceOnline ? state.connectedPlayers : null;
        presenceStatus.textContent = players
            ? `${players.length} cartón(es) conectado(s).`
            : "Sin conexión en tiempo real; la lista puede no estar actualizada.";
        connectedList.replaceChildren(...(players || []).map(player => {
            const item = document.createElement("li");
            const name = document.createElement("strong");
            name.textContent = player.name;
            const codeText = document.createElement("span");
            codeText.textContent = player.participationCode;
            const link = document.createElement("a");
            const url = new URL("InspectCard", base);
            url.searchParams.set("code", code);
            url.searchParams.set("player", player.participationCode);
            link.href = url.toString();
            link.target = "_blank";
            link.rel = "noopener";
            link.textContent = "Revisar cartón";
            item.append(name, codeText, link);
            return item;
        }));
        element("draw").disabled = state.ended || state.draws.length === 75 || revealing;
        element("join-controls").hidden = !!state.player || state.ended;
        element("player-controls").hidden = !state.player;
        const history = element("history");
        history.replaceChildren(...displayedDraws.map(n => {
            const span = document.createElement("span");
            span.textContent = ball(n);
            return span;
        }));
        const drawnNumbers = new Set(displayedDraws);
        const drawCount = element("draw-count");
        const countText = `${displayedDraws.length} de 75 bolas sorteadas`;
        if (drawCount.textContent !== countText)
            drawCount.textContent = countText;
        document.querySelectorAll("#number-board td[data-number]").forEach(cell => {
            const number = Number(cell.dataset.number);
            const drawn = drawnNumbers.has(number);
            cell.classList.toggle("drawn", drawn);
            cell.setAttribute("aria-label", `${ball(number)}: ${drawn ? "sorteado" : "pendiente"}`);
        });
        if (state.player) {
            element("player-name").textContent = state.player.name;
            element("participation-code").value = state.player.participationCode;
            element("mark-instructions").textContent = state.isHost
                ? "Tus números sorteados se marcan automáticamente. Podés marcar los demás manualmente."
                : "Marcá tus números. La validación usa las bolas sorteadas por el servidor.";
            const grid = element("card");
            grid.replaceChildren();
            for (const letter of "BINGO") {
                const heading = document.createElement("strong");
                heading.textContent = letter;
                grid.append(heading);
            }
            state.player.card.forEach((number, index) => {
                const button = document.createElement("button");
                button.type = "button";
                button.textContent = number ? String(number) : "Libre";
                const automatic = state.isHost && number !== 0 && displayedDraws.includes(number);
                button.className = number === 0 ? "free" : automatic || marks.has(index) ? "marked" : "";
                button.setAttribute("aria-pressed", String(number === 0 || automatic || marks.has(index)));
                if (automatic) {
                    button.setAttribute("aria-disabled", "true");
                    button.setAttribute("aria-label", `${number}, marcado automáticamente`);
                }
                if (number)
                    button.addEventListener("click", () => {
                        if (automatic)
                            return;
                        if (marks.has(index))
                            marks.delete(index);
                        else
                            marks.add(index);
                        if (latest)
                            render(latest);
                    });
                grid.append(button);
            });
        }
        showRecovery("host", state.isHost);
        showRecovery("player", !!state.player);
    }
    async function refresh() {
        if (refreshing) {
            refreshAgain = true;
            return;
        }
        refreshing = true;
        try {
            do {
                refreshAgain = false;
                render(await request(path));
            } while (refreshAgain);
        }
        catch (error) {
            showError(error);
        }
        finally {
            refreshing = false;
        }
    }
    async function action(suffix, data) {
        try {
            message.textContent = "";
            await request(`${path}/${suffix}`, "POST", data);
            await refresh();
        }
        catch (error) {
            showError(error);
        }
    }
    element("draw").addEventListener("click", () => void action("draw"));
    function presenceDisconnected() {
        presenceOnline = false;
        element("connected-players").replaceChildren();
        element("presence-status").textContent = "Sin conexión en tiempo real; la lista puede no estar actualizada.";
    }
    async function registerConnection() {
        await connection.invoke("JoinGame", code);
        await connection.invoke("RegisterPlayer", code);
        presenceOnline = true;
        await refresh();
    }
    async function connect() {
        if (connection.state !== "Disconnected")
            return;
        try {
            await connection.start();
            await registerConnection();
        }
        catch {
            presenceDisconnected();
            message.textContent = "Sin conexión en tiempo real; se actualizará periódicamente.";
            await connection.stop();
        }
    }
    element("join-form").addEventListener("submit", async (event) => {
        event.preventDefault();
        try {
            const credential = await request(`${path}/join`, "POST", { name: element("name").value });
            storeCredential(credential);
            showRecovery("player", true);
            message.textContent = "";
            await refresh();
            presenceDisconnected();
            await connection.stop();
            await connect();
        }
        catch (error) {
            showError(error);
        }
    });
    async function start() {
        const fragment = new URLSearchParams(location.hash.slice(1));
        const role = fragment.get("role");
        const token = fragment.get("token");
        if (role && token) {
            history.replaceState(null, "", location.pathname + location.search);
            try {
                await request(`${path}/recover`, "POST", { role, token });
                if (role === "host" || role === "player")
                    storeCredential({ code, role, token });
            }
            catch (error) {
                showError(error);
            }
        }
        await refresh();
        connection.on("GameChanged", () => void refresh());
        connection.onreconnecting(presenceDisconnected);
        connection.onclose(presenceDisconnected);
        connection.onreconnected(async () => {
            if (revealTimer !== null)
                window.clearTimeout(revealTimer);
            revealTimer = null;
            element("tombola").classList.remove("spinning");
            silenceTombola();
            lastDrawCount = null;
            try {
                await registerConnection();
            }
            catch {
                presenceDisconnected();
                message.textContent = "No se pudo actualizar la conexión en tiempo real.";
                await connection.stop();
            }
        });
        await connect();
        window.setInterval(() => { void refresh(); void connect(); }, 10000);
    }
    void start();
}
else if (document.getElementById("inspect-card")) {
    const query = new URLSearchParams(location.search);
    const code = (query.get("code") || "").trim().toUpperCase();
    const player = (query.get("player") || "").trim().toUpperCase();
    const path = `api/games/${encodeURIComponent(code)}/players/${encodeURIComponent(player)}/card`;
    let refreshing = false;
    let refreshAgain = false;
    async function refreshCard() {
        if (refreshing) {
            refreshAgain = true;
            return;
        }
        refreshing = true;
        try {
            do {
                refreshAgain = false;
                const state = await request(path);
                element("inspect-player-name").textContent = state.name;
                const grid = element("inspect-grid");
                grid.replaceChildren();
                for (const letter of "BINGO") {
                    const heading = document.createElement("strong");
                    heading.textContent = letter;
                    grid.append(heading);
                }
                const drawn = new Set(state.draws);
                state.card.forEach(number => {
                    const cell = document.createElement("div");
                    cell.textContent = number ? String(number) : "Libre";
                    const isDrawn = number !== 0 && drawn.has(number);
                    cell.className = number === 0 ? "card-cell free" : isDrawn ? "card-cell marked" : "card-cell";
                    cell.setAttribute("aria-label", number === 0 ? "Centro libre" :
                        `${number}, ${isDrawn ? "sorteado" : "pendiente"}`);
                    grid.append(cell);
                });
                message.textContent = "Cartón actualizado.";
            } while (refreshAgain);
        }
        catch (error) {
            element("inspect-grid").replaceChildren();
            element("inspect-player-name").textContent = "";
            showError(error);
        }
        finally {
            refreshing = false;
        }
    }
    async function startInspection() {
        if (!/^[0-9a-f]{32}$/i.test(player)) {
            message.textContent = "El código de participación debe tener 32 caracteres hexadecimales.";
            return;
        }
        await refreshCard();
        const connection = new signalR.HubConnectionBuilder()
            .withUrl(new URL("bingoHub", base).toString()).withAutomaticReconnect().build();
        connection.on("GameChanged", () => void refreshCard());
        connection.onreconnected(async () => { await connection.invoke("JoinGame", code); await refreshCard(); });
        async function connect() {
            if (connection.state !== "Disconnected")
                return;
            try {
                await connection.start();
                await connection.invoke("JoinGame", code);
                await refreshCard();
            }
            catch {
                message.textContent = "Sin conexión en tiempo real; se intentará actualizar periódicamente.";
            }
        }
        await connect();
        window.setInterval(() => { void refreshCard(); void connect(); }, 10000);
    }
    void startInspection();
}
