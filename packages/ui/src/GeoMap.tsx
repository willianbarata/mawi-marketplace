'use client';

import { useEffect, useRef } from 'react';
import Box from '@mui/material/Box';
import type * as Leaflet from 'leaflet';
import { colors } from '@mawi-market/tokens';
import 'leaflet/dist/leaflet.css';

export type LatLngPoint = { latitude: number; longitude: number };

/** Forma desenhada no mapa. Cores vêm de quem usa (tokens da tela). */
export type GeoShape =
  | { kind: 'polygon'; rings: LatLngPoint[][]; color: string; label?: string; dashed?: boolean }
  | { kind: 'circle'; center: LatLngPoint; radiusMeters: number; color: string; label?: string }
  | { kind: 'point'; at: LatLngPoint; color: string; label?: string };

export type GeoMapProps = {
  center: LatLngPoint;
  zoom?: number;
  shapes: GeoShape[];
  /** Clique no mapa (marcar loja, desenhar polígono, centro da cidade). */
  onPick?: (point: LatLngPoint) => void;
  height?: number;
  /** Texto para leitor de tela: o que o mapa mostra. */
  label: string;
};

/** Servidor de mapas: OSM em desenvolvimento; na produção, o do ADR-004 via NEXT_PUBLIC_MAP_TILES_URL. */
const tilesUrl = process.env.NEXT_PUBLIC_MAP_TILES_URL ?? 'https://tile.openstreetmap.org/{z}/{x}/{y}.png';
const attribution = process.env.NEXT_PUBLIC_MAP_ATTRIBUTION ?? '&copy; colaboradores do OpenStreetMap';

/**
 * Mapa com Leaflet direto (BSD-2; o react-leaflet tem licença Hippocratic, fora da regra 10 do CLAUDE.md).
 * O Leaflet só existe no navegador: é importado dentro do efeito.
 */
export function GeoMap({ center, zoom = 13, shapes, onPick, height = 360, label }: GeoMapProps) {
  const element = useRef<HTMLDivElement>(null);
  const map = useRef<Leaflet.Map>(null);
  const layer = useRef<Leaflet.LayerGroup>(null);
  const leaflet = useRef<typeof Leaflet>(null);
  const pick = useRef(onPick);
  pick.current = onPick;
  const latest = useRef(shapes);
  latest.current = shapes;

  useEffect(() => {
    let cancelled = false;
    void import('leaflet').then((L) => {
      if (cancelled || !element.current || map.current) return;
      leaflet.current = L;
      const m = L.map(element.current, { center: [center.latitude, center.longitude], zoom });
      L.tileLayer(tilesUrl, { attribution, maxZoom: 19 }).addTo(m);
      m.on('click', (e: Leaflet.LeafletMouseEvent) => pick.current?.({ latitude: round(e.latlng.lat), longitude: round(e.latlng.lng) }));
      map.current = m;
      layer.current = L.layerGroup().addTo(m);
      draw(L, layer.current, latest.current);
    });
    return () => {
      cancelled = true;
      map.current?.remove();
      map.current = null;
    };
    // O mapa nasce uma vez; centro e formas mudam pelos efeitos abaixo.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  useEffect(() => {
    if (leaflet.current && layer.current) draw(leaflet.current, layer.current, shapes);
  }, [shapes]);

  useEffect(() => {
    map.current?.setView([center.latitude, center.longitude], map.current.getZoom());
  }, [center.latitude, center.longitude]);

  return (
    <Box
      ref={element}
      role="img"
      aria-label={label}
      data-testid="geo-map"
      sx={{ height, width: '100%', borderRadius: 2, overflow: 'hidden', border: 1, borderColor: 'divider', cursor: onPick ? 'crosshair' : undefined }}
    />
  );
}

function draw(L: typeof Leaflet, group: Leaflet.LayerGroup, shapes: GeoShape[]) {
  group.clearLayers();
  for (const shape of shapes) {
    let drawn: Leaflet.Layer;
    if (shape.kind === 'polygon') {
      drawn = L.polygon(
        shape.rings.map((ring) => ring.map((p) => [p.latitude, p.longitude] as [number, number])),
        { color: shape.color, weight: 2, fillOpacity: 0.12, dashArray: shape.dashed ? '6 6' : undefined },
      );
    } else if (shape.kind === 'circle') {
      drawn = L.circle([shape.center.latitude, shape.center.longitude], { radius: shape.radiusMeters, color: shape.color, weight: 2, fillOpacity: 0.1 });
    } else {
      // Marcador em círculo: evita os ícones PNG do Leaflet, que se perdem no empacotamento.
      drawn = L.circleMarker([shape.at.latitude, shape.at.longitude], { radius: 8, color: colors.surface.paper, weight: 2, fillColor: shape.color, fillOpacity: 1 });
    }

    if (shape.label) drawn.bindTooltip(shape.label);
    group.addLayer(drawn);
  }
}

const round = (value: number) => Math.round(value * 1e6) / 1e6;
