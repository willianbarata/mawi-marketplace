'use client';

import { useEffect, useMemo, useState } from 'react';
import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import Card from '@mui/material/Card';
import CardContent from '@mui/material/CardContent';
import Chip from '@mui/material/Chip';
import MenuItem from '@mui/material/MenuItem';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { ApiError } from '@mawi-market/api-client';
import { getDeliveryZones, getGetDeliveryZonesQueryKey, setDeliveryZones, type BandDto, type DeliveryAreaDto } from '@mawi-market/api-client/generated';
import { t, type MessageKey } from '@mawi-market/i18n';
import { colors } from '@mawi-market/tokens';
import { GeoMap, type GeoShape, type LatLngPoint } from '@mawi-market/ui';

const k = (key: string) => key as MessageKey;
const kinds = ['radius', 'polygon', 'neighborhoods'] as const;
type Kind = (typeof kinds)[number];
const bandColors = [colors.brand.main, colors.accent.main, colors.success, colors.info, colors.warning];
const maxBands = 5;
const fallbackCenter: LatLngPoint = { latitude: -22.32, longitude: -49.07 };

type Draft = { kind: Kind; radiusKm: string; polygon: LatLngPoint[]; neighborhoodIds: string[]; fee: string; eta: string };

const reais = (cents: number) => (cents / 100).toFixed(2).replace('.', ',');
const cents = (value: string) => Math.round(Number(value.replace(/\./g, '').replace(',', '.')) * 100);

function toDraft(band: BandDto): Draft {
  return {
    kind: (kinds as readonly string[]).includes(band.kind) ? (band.kind as Kind) : 'radius',
    radiusKm: band.radiusKm != null ? String(band.radiusKm).replace('.', ',') : '2',
    polygon: band.polygon ?? [],
    neighborhoodIds: band.neighborhoodIds ?? [],
    fee: reais(band.feeCents),
    eta: String(band.etaMinutes),
  };
}

function toBand(draft: Draft): BandDto {
  return {
    kind: draft.kind,
    radiusKm: draft.kind === 'radius' ? Number(draft.radiusKm.replace(',', '.')) : null,
    polygon: draft.kind === 'polygon' ? draft.polygon : null,
    neighborhoodIds: draft.kind === 'neighborhoods' ? draft.neighborhoodIds : null,
    feeCents: cents(draft.fee),
    etaMinutes: Number(draft.eta),
  };
}

/** Áreas de entrega da loja (SPEC-GEO-001 §5.2, RN-GEO-05). Dono e gerente editam; os demais só veem. */
export function DeliveryZonesTab({ canEdit }: { canEdit: boolean }) {
  const queryClient = useQueryClient();
  const zones = useQuery({ queryKey: getGetDeliveryZonesQueryKey(), queryFn: async () => (await getDeliveryZones()).data as DeliveryAreaDto });
  const [origin, setOrigin] = useState<LatLngPoint>();
  const [drafts, setDrafts] = useState<Draft[]>([]);
  const [drawing, setDrawing] = useState<number>();
  const [notice, setNotice] = useState<string>();
  const [error, setError] = useState<string>();
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    const data = zones.data;
    if (!data) return;
    setOrigin(data.originLatitude != null && data.originLongitude != null ? { latitude: data.originLatitude, longitude: data.originLongitude } : undefined);
    setDrafts(data.bands.map(toDraft));
  }, [zones.data]);

  const city = zones.data?.city ?? null;
  const neighborhoods = useMemo(() => zones.data?.neighborhoods ?? [], [zones.data]);
  const update = (index: number, change: Partial<Draft>) => setDrafts((all) => all.map((d, i) => (i === index ? { ...d, ...change } : d)));

  function pick(point: LatLngPoint) {
    if (!canEdit) return;
    if (drawing !== undefined) {
      setDrafts((all) => all.map((d, i) => (i === drawing ? { ...d, polygon: [...d.polygon, point] } : d)));
    } else {
      setOrigin(point);
    }
  }

  const shapes = useMemo<GeoShape[]>(() => {
    const list: GeoShape[] = [];
    drafts.forEach((d, i) => {
      const color = bandColors[i % bandColors.length]!;
      const label = t('geo.zones.band', { n: i + 1 });
      const radius = Number(d.radiusKm.replace(',', '.')) * 1000;
      if (d.kind === 'radius' && origin && radius > 0) list.push({ kind: 'circle', center: origin, radiusMeters: radius, color, label });
      if (d.kind === 'polygon' && d.polygon.length > 0) list.push({ kind: 'polygon', rings: [d.polygon], color, label });
      if (d.kind === 'neighborhoods') {
        for (const n of neighborhoods.filter((n) => d.neighborhoodIds.includes(n.id))) {
          list.push({ kind: 'polygon', rings: n.area.map((r) => r.points), color, label: `${label}: ${n.name}` });
        }
      }
    });
    if (origin) list.push({ kind: 'point', at: origin, color: colors.text.primary, label: t('geo.zones.origin') });
    return list;
  }, [drafts, origin, neighborhoods]);

  async function save() {
    setBusy(true);
    setError(undefined);
    setNotice(undefined);
    try {
      await setDeliveryZones({ originLatitude: origin?.latitude ?? null, originLongitude: origin?.longitude ?? null, bands: drafts.map(toBand) });
      setDrawing(undefined);
      setNotice(t('geo.zones.saved'));
      await queryClient.invalidateQueries({ queryKey: getGetDeliveryZonesQueryKey() });
    } catch (e) {
      setError(e instanceof ApiError ? e.message : t('common.error'));
    } finally {
      setBusy(false);
    }
  }

  if (!zones.data) return null;
  const center = origin ?? (city ? { latitude: city.latitude, longitude: city.longitude } : fallbackCenter);

  return (
    <Stack spacing={2}>
      <Typography variant="h6" component="h3">
        {t('geo.zones.title')}
      </Typography>
      <Alert severity="info">{t('geo.zones.help')}</Alert>
      {!city && <Alert severity="warning">{t('geo.zones.noCity')}</Alert>}
      {!canEdit && <Alert severity="info">{t('geo.zones.readOnly')}</Alert>}
      <Typography variant="body2" color="text.secondary">
        {drawing !== undefined
          ? t('geo.zones.drawing', { count: drafts[drawing]?.polygon.length ?? 0 })
          : origin
            ? `${t('geo.zones.origin')}: ${origin.latitude}, ${origin.longitude}`
            : t('geo.zones.originHelp')}
      </Typography>
      <GeoMap center={center} zoom={13} shapes={shapes} onPick={canEdit ? pick : undefined} label={t('geo.zones.map')} />
      {drafts.map((d, i) => (
        <Card key={i} variant="outlined" sx={{ borderLeft: 6, borderLeftColor: bandColors[i % bandColors.length] }}>
          <CardContent>
            <Stack spacing={1.5}>
              <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1} alignItems={{ sm: 'center' }}>
                <Typography fontWeight={700} sx={{ minWidth: 70 }}>
                  {t('geo.zones.band', { n: i + 1 })}
                </Typography>
                <TextField
                  select
                  size="small"
                  label={t('geo.zones.kind')}
                  value={d.kind}
                  disabled={!canEdit}
                  onChange={(e) => update(i, { kind: e.target.value as Kind })}
                  sx={{ minWidth: 170 }}
                >
                  {kinds.map((kind) => (
                    <MenuItem key={kind} value={kind} disabled={kind === 'neighborhoods' && neighborhoods.length === 0}>
                      {t(k(`geo.zones.kinds.${kind}`))}
                    </MenuItem>
                  ))}
                </TextField>
                {d.kind === 'radius' && (
                  <TextField size="small" label={t('geo.zones.radius')} value={d.radiusKm} disabled={!canEdit} onChange={(e) => update(i, { radiusKm: e.target.value })} slotProps={{ htmlInput: { inputMode: 'decimal' } }} sx={{ width: 110 }} />
                )}
                <TextField size="small" label={t('geo.zones.fee')} value={d.fee} disabled={!canEdit} onChange={(e) => update(i, { fee: e.target.value })} slotProps={{ htmlInput: { inputMode: 'decimal' } }} sx={{ width: 110 }} />
                <TextField size="small" label={t('geo.zones.eta')} value={d.eta} disabled={!canEdit} onChange={(e) => update(i, { eta: e.target.value })} slotProps={{ htmlInput: { inputMode: 'numeric' } }} sx={{ width: 110 }} />
                {canEdit && (
                  <Button color="error" onClick={() => { setDrafts((all) => all.filter((_, j) => j !== i)); setDrawing(undefined); }}>
                    {t('geo.zones.remove')}
                  </Button>
                )}
              </Stack>
              {d.kind === 'polygon' && canEdit && (
                <Stack direction="row" spacing={1}>
                  <Button variant={drawing === i ? 'contained' : 'outlined'} onClick={() => setDrawing(drawing === i ? undefined : i)}>
                    {drawing === i ? t('geo.zones.drawing', { count: d.polygon.length }) : t('geo.zones.draw')}
                  </Button>
                  <Button onClick={() => update(i, { polygon: [] })} disabled={d.polygon.length === 0}>
                    {t('geo.zones.clear')}
                  </Button>
                </Stack>
              )}
              {d.kind === 'neighborhoods' && (
                <Stack direction="row" spacing={1} flexWrap="wrap" useFlexGap>
                  {neighborhoods.map((n) => {
                    const on = d.neighborhoodIds.includes(n.id);
                    return (
                      <Chip
                        key={n.id}
                        label={n.name}
                        color={on ? 'primary' : 'default'}
                        variant={on ? 'filled' : 'outlined'}
                        disabled={!canEdit}
                        onClick={() => update(i, { neighborhoodIds: on ? d.neighborhoodIds.filter((x) => x !== n.id) : [...d.neighborhoodIds, n.id] })}
                      />
                    );
                  })}
                </Stack>
              )}
            </Stack>
          </CardContent>
        </Card>
      ))}
      {notice && <Alert severity="success">{notice}</Alert>}
      {error && <Alert severity="error">{error}</Alert>}
      {canEdit && (
        <Stack direction="row" spacing={1}>
          <Button
            variant="outlined"
            disabled={drafts.length >= maxBands}
            onClick={() => setDrafts((all) => [...all, { kind: 'radius', radiusKm: '2', polygon: [], neighborhoodIds: [], fee: '5,00', eta: '40' }])}
          >
            {t('geo.zones.add')}
          </Button>
          <Button variant="contained" onClick={() => void save()} disabled={busy}>
            {t('geo.zones.save')}
          </Button>
        </Stack>
      )}
    </Stack>
  );
}
