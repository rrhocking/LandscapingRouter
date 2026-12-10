// Draws the day's route on a real street map (Leaflet + OpenStreetMap tiles).
// Blazor calls the exported functions below; each one is keyed by the map's <div> element.
//
// Security notes:
// - Leaflet is loaded from a CDN with Subresource Integrity (SRI). The browser refuses the file
//   if even one byte differs from the hash below, so a compromised CDN cannot inject code.
// - Customer names are passed to Leaflet as DOM text nodes, never as HTML strings, so a name like
//   "<script>" is shown as text and cannot run.
// - The browser downloads map tiles from tile.openstreetmap.org. That server learns which area is
//   being viewed (and the visitor's IP address). App:ShowStreetMap=false turns the map off.

const LEAFLET_CSS = {
    url: "https://unpkg.com/leaflet@1.9.4/dist/leaflet.css",
    integrity: "sha256-p4NxAoJBhIIN+hmNHrzRCf9tD/miZyoHS5obTRR9BMY="
};
const LEAFLET_JS = {
    url: "https://unpkg.com/leaflet@1.9.4/dist/leaflet.js",
    integrity: "sha256-20nQCchB9co0qIjJZRGuk2/Z9VM+kNiyxNV1lvTlZBo="
};
const TILE_URL = "https://tile.openstreetmap.org/{z}/{x}/{y}.png";
const ATTRIBUTION = '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a> contributors';
// Added once a road route is drawn. The routing service asks for this credit.
const ROUTE_ATTRIBUTION = 'Routes by <a href="https://openrouteservice.org/">openrouteservice.org</a>';

let leafletPromise = null;
const maps = new WeakMap(); // map <div> -> { map, layer, depot, points }

function loadLeaflet() {
    if (window.L) return Promise.resolve(window.L);
    if (leafletPromise) return leafletPromise;

    leafletPromise = new Promise((resolve, reject) => {
        const css = document.createElement("link");
        css.rel = "stylesheet";
        css.href = LEAFLET_CSS.url;
        css.integrity = LEAFLET_CSS.integrity;
        css.crossOrigin = "";
        document.head.appendChild(css);

        const script = document.createElement("script");
        script.src = LEAFLET_JS.url;
        script.integrity = LEAFLET_JS.integrity;
        script.crossOrigin = "";
        script.onload = () => resolve(window.L);
        script.onerror = () => {
            leafletPromise = null; // allow a retry on the next attempt
            reject(new Error("Leaflet could not be loaded."));
        };
        document.head.appendChild(script);
    });
    return leafletPromise;
}

function textElement(text) {
    const span = document.createElement("span");
    span.textContent = text; // textContent never interprets HTML
    return span;
}

export async function create(element, depotLat, depotLon) {
    const L = await loadLeaflet();
    if (maps.has(element)) return;

    const map = L.map(element, { scrollWheelZoom: false }) // the page keeps scrolling normally
        .setView([depotLat, depotLon], 12);
    L.tileLayer(TILE_URL, { maxZoom: 19, attribution: ATTRIBUTION }).addTo(map);

    maps.set(element, {
        map,
        layer: L.layerGroup().addTo(map),
        depot: [depotLat, depotLon],
        points: [[depotLat, depotLon]]
    });
}

// stops: [{ lat, lon, number, name }] in visiting order.
// roadPath: optional [[lat, lon], ...] line that follows the roads. Without it the route is drawn as straight lines.
export function setStops(element, stops, roadPath) {
    const state = maps.get(element);
    if (!state) return;
    const L = window.L;

    state.layer.clearLayers();

    const depotMarker = L.marker(state.depot, {
        icon: L.divIcon({ className: "sm-depot", iconSize: [18, 18] }),
        keyboard: false
    });
    depotMarker.bindTooltip(textElement("Shop (start and end of the day)"));
    state.layer.addLayer(depotMarker);

    const path = [state.depot];
    for (const stop of stops) {
        const point = [stop.lat, stop.lon];
        path.push(point);

        const marker = L.marker(point, {
            icon: L.divIcon({
                className: "sm-stop",
                iconSize: [26, 26],
                html: textElement(String(stop.number))
            }),
            keyboard: false
        });
        marker.bindTooltip(textElement(`${stop.number}. ${stop.name}`));
        state.layer.addLayer(marker);
    }
    path.push(state.depot);

    const onRoads = Array.isArray(roadPath) && roadPath.length > 1;
    const line = onRoads ? roadPath : path;

    state.layer.addLayer(L.polyline(line, { color: "#2f7a43", weight: onRoads ? 5 : 4, opacity: 0.8 }));
    if (onRoads && !state.routeAttribution) {
        state.map.attributionControl.addAttribution(ROUTE_ATTRIBUTION);
        state.routeAttribution = true;
    }

    state.points = line;
    fit(element);
}

export function fit(element) {
    const state = maps.get(element);
    if (!state) return;
    const L = window.L;

    if (state.points.length > 1) {
        state.map.fitBounds(L.latLngBounds(state.points), { padding: [28, 28] });
    } else {
        state.map.setView(state.depot, 12);
    }
}

// Leaflet measures its <div> once. After the panel is hidden and shown again it must measure again.
export function refresh(element) {
    const state = maps.get(element);
    if (!state) return;
    state.map.invalidateSize();
    fit(element);
}

export function destroy(element) {
    const state = maps.get(element);
    if (!state) return;
    state.map.remove();
    maps.delete(element);
}
