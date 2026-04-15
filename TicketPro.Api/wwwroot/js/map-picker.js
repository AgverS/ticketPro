(function () {
    const contexts = {};

    function dispatchValue(input, value) {
        if (!input) {
            return;
        }

        input.value = value;
        input.dispatchEvent(new Event("input", { bubbles: true }));
        input.dispatchEvent(new Event("change", { bubbles: true }));
    }

    function parseOrDefault(value, fallback) {
        const parsed = Number.parseFloat(value);
        return Number.isFinite(parsed) ? parsed : fallback;
    }

    function syncFromInputs(context) {
        const latInput = document.getElementById(context.latInputId);
        const lngInput = document.getElementById(context.lngInputId);
        const lat = parseOrDefault(latInput && latInput.value, context.defaultLat);
        const lng = parseOrDefault(lngInput && lngInput.value, context.defaultLng);
        context.marker.setLatLng([lat, lng]);
        context.map.setView([lat, lng]);
    }

    function bindInputListeners(context) {
        const latInput = document.getElementById(context.latInputId);
        const lngInput = document.getElementById(context.lngInputId);
        if (!latInput || !lngInput || latInput.dataset.mapBound === "true") {
            return;
        }

        const handler = function () {
            syncFromInputs(context);
        };

        latInput.addEventListener("change", handler);
        lngInput.addEventListener("change", handler);
        latInput.dataset.mapBound = "true";
        lngInput.dataset.mapBound = "true";
    }

    function updateInputs(context, lat, lng) {
        const latInput = document.getElementById(context.latInputId);
        const lngInput = document.getElementById(context.lngInputId);
        dispatchValue(latInput, lat.toFixed(6));
        dispatchValue(lngInput, lng.toFixed(6));
    }

    window.ticketProMap = {
        initOrUpdatePicker: function (mapId, latInputId, lngInputId, initialLat, initialLng) {
            if (!window.L) {
                return;
            }

            const mapElement = document.getElementById(mapId);
            if (!mapElement) {
                return;
            }

            const lat = parseOrDefault(initialLat, 55.7558);
            const lng = parseOrDefault(initialLng, 37.6173);
            let context = contexts[mapId];

            if (!context) {
                const map = L.map(mapElement).setView([lat, lng], 13);
                L.tileLayer("https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png", {
                    maxZoom: 19,
                    attribution: "&copy; OpenStreetMap contributors"
                }).addTo(map);

                const marker = L.marker([lat, lng], { draggable: true }).addTo(map);
                context = {
                    map,
                    marker,
                    latInputId,
                    lngInputId,
                    defaultLat: lat,
                    defaultLng: lng
                };

                map.on("click", function (event) {
                    marker.setLatLng(event.latlng);
                    updateInputs(context, event.latlng.lat, event.latlng.lng);
                });

                marker.on("dragend", function () {
                    const position = marker.getLatLng();
                    updateInputs(context, position.lat, position.lng);
                });

                contexts[mapId] = context;
            } else {
                context.latInputId = latInputId;
                context.lngInputId = lngInputId;
                context.defaultLat = lat;
                context.defaultLng = lng;
                context.marker.setLatLng([lat, lng]);
                context.map.setView([lat, lng]);
            }

            bindInputListeners(context);
            window.setTimeout(function () {
                context.map.invalidateSize();
            }, 0);
        }
    };
})();
