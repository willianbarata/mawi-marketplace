'use client';

import { useRef, useState } from 'react';
import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import IconButton from '@mui/material/IconButton';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { ApiError, apiUrl } from '@mawi-market/api-client';
import { deleteCatalogItemPhoto, uploadCatalogItemPhoto, type ItemDto } from '@mawi-market/api-client/generated';
import { t } from '@mawi-market/i18n';

/** Fotos do item (SPEC-CAT-001 RN-CAT-01): até 5, a primeira é a capa. Miniatura gerada no servidor. */
export function ItemPhotos({ item, onChanged }: { item: ItemDto; onChanged: () => Promise<unknown> }) {
  const input = useRef<HTMLInputElement>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string>();

  async function run(action: () => Promise<unknown>) {
    setBusy(true);
    setError(undefined);
    try {
      await action();
      await onChanged();
    } catch (e) {
      setError(e instanceof ApiError ? (e.problem.detail ?? e.message) : t('common.error'));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Stack spacing={1}>
      <Typography variant="subtitle2">{t('catalog.photos')}</Typography>
      <Stack direction="row" spacing={1} flexWrap="wrap" useFlexGap>
        {item.photos.map((p, i) => (
          <Stack key={p.id} alignItems="center" data-testid="item-photo">
            <img src={apiUrl(p.thumbUrl)} alt={i === 0 ? t('catalog.coverPhoto') : t('catalog.photo')} width={88} height={88} style={{ objectFit: 'cover', borderRadius: 8 }} />
            <IconButton size="small" disabled={busy} aria-label={t('catalog.removePhoto')} onClick={() => run(() => deleteCatalogItemPhoto(item.id, p.id))}>
              ✕
            </IconButton>
          </Stack>
        ))}
      </Stack>
      <input
        ref={input}
        type="file"
        accept="image/jpeg,image/png,image/webp"
        hidden
        data-testid="item-photo-input"
        onChange={(e) => {
          const file = e.target.files?.[0];
          e.target.value = '';
          if (file) void run(() => uploadCatalogItemPhoto(item.id, { file }));
        }}
      />
      {item.photos.length < 5 && (
        <Button size="small" variant="outlined" disabled={busy} sx={{ alignSelf: 'flex-start' }} onClick={() => input.current?.click()}>
          {t('catalog.addPhoto')}
        </Button>
      )}
      <Typography variant="caption" color="text.secondary">
        {t('catalog.photosHelp')}
      </Typography>
      {error && <Alert severity="error">{error}</Alert>}
    </Stack>
  );
}
