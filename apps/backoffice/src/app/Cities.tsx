'use client';

import { useMemo, useState, type ChangeEvent, type FormEvent } from 'react';
import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import Card from '@mui/material/Card';
import CardContent from '@mui/material/CardContent';
import Chip from '@mui/material/Chip';
import List from '@mui/material/List';
import ListItemButton from '@mui/material/ListItemButton';
import ListItemText from '@mui/material/ListItemText';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { ApiError } from '@mawi-market/api-client';
import {
  createCity,
  getListCitiesQueryKey,
  getListNeighborhoodsQueryKey,
  importNeighborhoods,
  listCities,
  listNeighborhoods,
  openCity,
  pauseCity,
  type AdminCityDto,
  type NeighborhoodDto,
} from '@mawi-market/api-client/generated';
import { t, type MessageKey } from '@mawi-market/i18n';
import { colors } from '@mawi-market/tokens';
import { GeoMap, type GeoShape, type LatLngPoint } from '@mawi-market/ui';

const k = (key: string) => key as MessageKey;
const statusColor = { open: 'success', paused: 'warning', pre_launch: 'default' } as const;
const fallbackCenter: LatLngPoint = { latitude: -22.32, longitude: -49.07 };

const message = (e: unknown) => (e instanceof ApiError ? (e.status === 403 ? t('geo.cities.noAccess') : e.message) : t('common.error'));

/** Cidades atendidas (SPEC-GEO-001 §5.3): cadastro, abertura/pausa e bairros. Exige geo.manage. */
export function Cities() {
  const queryClient = useQueryClient();
  const cities = useQuery({ queryKey: getListCitiesQueryKey(), queryFn: async () => (await listCities()).data as AdminCityDto[], retry: false });
  const [selectedId, setSelectedId] = useState<string>();
  const [notice, setNotice] = useState<string>();
  const [error, setError] = useState<string>();
  const selected = cities.data?.find((c) => c.id === selectedId) ?? cities.data?.[0];

  const neighborhoods = useQuery({
    queryKey: getListNeighborhoodsQueryKey(selected?.id ?? ''),
    queryFn: async () => (await listNeighborhoods(selected!.id)).data as NeighborhoodDto[],
    enabled: !!selected,
  });

  async function run(action: () => Promise<unknown>, done?: string) {
    setError(undefined);
    setNotice(undefined);
    try {
      await action();
      if (done) setNotice(done);
      await queryClient.invalidateQueries({ predicate: (q) => /^\/api\/v1\/(admin|geo)\/cities/.test(String(q.queryKey[0])) });
    } catch (e) {
      setError(message(e));
    }
  }

  async function upload(event: ChangeEvent<HTMLInputElement>) {
    const file = event.target.files?.[0];
    event.target.value = '';
    if (!file || !selected) return;
    const geoJson = await file.text();
    await run(async () => {
      const response = await importNeighborhoods(selected.id, { geoJson });
      setNotice(t('geo.cities.imported', { count: response.data as number }));
    });
  }

  const shapes = useMemo<GeoShape[]>(() => {
    if (!selected) return [];
    return [
      { kind: 'polygon', rings: selected.boundary.map((r) => r.points), color: colors.brand.main, dashed: true, label: selected.name },
      ...(neighborhoods.data ?? []).map<GeoShape>((n) => ({ kind: 'polygon', rings: n.area.map((r) => r.points), color: colors.accent.main, label: n.name })),
    ];
  }, [selected, neighborhoods.data]);

  if (cities.error) return <Alert severity="error">{message(cities.error)}</Alert>;

  return (
    <Stack spacing={2}>
      <Alert severity="info">{t('geo.cities.help')}</Alert>
      {notice && <Alert severity="success">{notice}</Alert>}
      {error && <Alert severity="error">{error}</Alert>}
      <Stack direction={{ xs: 'column', md: 'row' }} spacing={2} alignItems="stretch">
        <Card variant="outlined" sx={{ flex: 1, minWidth: 260 }}>
          <List dense aria-label={t('geo.cities.title')}>
            {cities.data?.length === 0 && (
              <Typography color="text.secondary" sx={{ p: 2 }}>
                {t('geo.cities.empty')}
              </Typography>
            )}
            {cities.data?.map((c) => (
              <ListItemButton key={c.id} selected={c.id === selected?.id} onClick={() => setSelectedId(c.id)}>
                <ListItemText primary={`${c.name}/${c.state}`} secondary={t('geo.cities.neighborhoods', { count: c.neighborhoods })} />
                <Chip size="small" label={t(k(`geo.status.${c.status}`))} color={statusColor[c.status as keyof typeof statusColor] ?? 'default'} />
              </ListItemButton>
            ))}
          </List>
        </Card>
        {selected && (
          <Card variant="outlined" sx={{ flex: 2 }}>
            <CardContent>
              <Stack spacing={1.5}>
                <Stack direction="row" spacing={1} alignItems="center" flexWrap="wrap" useFlexGap>
                  <Typography variant="h6" component="h3" sx={{ flex: 1 }}>
                    {selected.name}/{selected.state} · IBGE {selected.ibgeCode}
                  </Typography>
                  {selected.status !== 'open' ? (
                    <Button variant="contained" color="success" onClick={() => void run(() => openCity(selected.id))}>
                      {t('geo.cities.open')}
                    </Button>
                  ) : (
                    <Button variant="outlined" color="warning" onClick={() => void run(() => pauseCity(selected.id))}>
                      {t('geo.cities.pause')}
                    </Button>
                  )}
                  <Button component="label" variant="outlined">
                    {t('geo.cities.importNeighborhoods')}
                    <input hidden type="file" accept=".json,.geojson,application/geo+json,application/json" onChange={(e) => void upload(e)} />
                  </Button>
                </Stack>
                <GeoMap
                  center={{ latitude: selected.latitude, longitude: selected.longitude }}
                  zoom={12}
                  shapes={shapes}
                  label={t('geo.cities.map', { city: selected.name })}
                />
              </Stack>
            </CardContent>
          </Card>
        )}
      </Stack>
      <NewCity onCreated={(id) => void run(async () => setSelectedId(id), t('geo.cities.created'))} />
    </Stack>
  );
}

function NewCity({ onCreated }: { onCreated: (id: string) => void }) {
  const [form, setForm] = useState({ name: '', state: '', ibgeCode: '', radiusKm: '10' });
  const [center, setCenter] = useState<LatLngPoint>();
  const [error, setError] = useState<string>();
  const set = (field: keyof typeof form) => (e: ChangeEvent<HTMLInputElement>) => setForm({ ...form, [field]: e.target.value });

  async function submit(event: FormEvent) {
    event.preventDefault();
    if (!center) return;
    setError(undefined);
    try {
      const response = await createCity({
        name: form.name,
        state: form.state.toUpperCase(),
        ibgeCode: form.ibgeCode,
        latitude: center.latitude,
        longitude: center.longitude,
        radiusKm: Number(form.radiusKm.replace(',', '.')),
        boundary: null,
      });
      setForm({ name: '', state: '', ibgeCode: '', radiusKm: '10' });
      setCenter(undefined);
      onCreated((response.data as { id: string }).id);
    } catch (e) {
      setError(message(e));
    }
  }

  const radius = Number(form.radiusKm.replace(',', '.')) * 1000;
  return (
    <Card variant="outlined">
      <CardContent>
        <Stack component="form" spacing={1.5} onSubmit={submit}>
          <Typography variant="h6" component="h3">
            {t('geo.cities.create')}
          </Typography>
          {error && <Alert severity="error">{error}</Alert>}
          <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1}>
            <TextField size="small" label={t('geo.cities.name')} value={form.name} onChange={set('name')} required sx={{ flex: 2 }} />
            <TextField size="small" label={t('geo.cities.state')} value={form.state} onChange={set('state')} required slotProps={{ htmlInput: { maxLength: 2 } }} sx={{ width: 80 }} />
            <TextField size="small" label={t('geo.cities.ibge')} value={form.ibgeCode} onChange={set('ibgeCode')} required slotProps={{ htmlInput: { inputMode: 'numeric', maxLength: 7 } }} />
            <TextField size="small" label={t('geo.cities.radius')} value={form.radiusKm} onChange={set('radiusKm')} required slotProps={{ htmlInput: { inputMode: 'decimal' } }} sx={{ width: 160 }} />
          </Stack>
          <Typography variant="body2" color="text.secondary">
            {center ? `${center.latitude}, ${center.longitude}` : t('geo.cities.pickCenter')}
          </Typography>
          <GeoMap
            center={center ?? fallbackCenter}
            zoom={9}
            height={280}
            onPick={setCenter}
            label={t('geo.cities.pickCenter')}
            shapes={center && radius > 0 ? [{ kind: 'circle', center, radiusMeters: radius, color: colors.brand.main }, { kind: 'point', at: center, color: colors.brand.main }] : []}
          />
          <Button type="submit" variant="contained" disabled={!center || !form.name || form.state.length !== 2 || form.ibgeCode.length !== 7}>
            {t('geo.cities.create')}
          </Button>
        </Stack>
      </CardContent>
    </Card>
  );
}
