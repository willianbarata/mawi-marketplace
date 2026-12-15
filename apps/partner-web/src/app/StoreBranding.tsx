'use client';

import { useRef, useState } from 'react';
import Alert from '@mui/material/Alert';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Card from '@mui/material/Card';
import CardContent from '@mui/material/CardContent';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { ApiError, apiUrl } from '@mawi-market/api-client';
import {
  deleteSellerCover,
  deleteSellerLogo,
  uploadSellerCover,
  uploadSellerLogo,
  type SellerProfileDto,
} from '@mawi-market/api-client/generated';
import { t } from '@mawi-market/i18n';
import { colors } from '@mawi-market/tokens';

function initialsOf(name: string): string {
  return name
    .trim()
    .split(/\s+/)
    .slice(0, 2)
    .map((p) => p[0]?.toUpperCase() ?? '')
    .join('');
}

/** Identidade visual da loja (SPEC-SEL-003): upload, troca e remoção de logo e capa. */
export function StoreBranding({
  store,
  editable,
  onChanged,
}: {
  store: SellerProfileDto;
  editable: boolean;
  onChanged: () => Promise<unknown>;
}) {
  const logoInput = useRef<HTMLInputElement>(null);
  const coverInput = useRef<HTMLInputElement>(null);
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

  const logoSrc = store.logoThumbUrl ?? store.logoUrl;
  const coverSrc = store.coverThumbUrl ?? store.coverUrl;

  return (
    <Card variant="outlined" data-testid="store-branding">
      <CardContent>
        <Stack spacing={2}>
          <Box>
            <Typography variant="subtitle1" fontWeight={700}>
              {t('store.branding.title')}
            </Typography>
            <Typography variant="caption" color="text.secondary">
              {t('store.branding.help')}
            </Typography>
          </Box>

          <Stack direction={{ xs: 'column', sm: 'row' }} spacing={2} alignItems={{ xs: 'flex-start', sm: 'center' }}>
            <Box>
              <Typography variant="subtitle2" sx={{ mb: 0.75 }}>
                {t('store.branding.logo')}
              </Typography>
              {logoSrc ? (
                <Box
                  component="img"
                  src={apiUrl(logoSrc)}
                  alt={t('store.branding.logoAlt', { name: store.tradeName })}
                  data-testid="branding-logo-preview"
                  sx={{
                    width: 80,
                    height: 80,
                    borderRadius: 2,
                    objectFit: 'cover',
                    display: 'block',
                    border: 1,
                    borderColor: colors.surface.border,
                    bgcolor: colors.surface.muted,
                  }}
                />
              ) : (
                <Box
                  data-testid="branding-logo-empty"
                  sx={{
                    width: 80,
                    height: 80,
                    borderRadius: 2,
                    display: 'flex',
                    alignItems: 'center',
                    justifyContent: 'center',
                    bgcolor: colors.surface.muted,
                    color: colors.brand.main,
                    fontWeight: 800,
                    fontSize: 22,
                    border: 1,
                    borderColor: colors.surface.border,
                  }}
                >
                  {initialsOf(store.tradeName) || t('store.branding.emptyLogo')}
                </Box>
              )}
            </Box>
            {editable && (
              <Stack direction="row" spacing={1} flexWrap="wrap" useFlexGap>
                <input
                  ref={logoInput}
                  type="file"
                  accept="image/jpeg,image/png,image/webp"
                  hidden
                  data-testid="branding-logo-input"
                  onChange={(e) => {
                    const file = e.target.files?.[0];
                    e.target.value = '';
                    if (file) void run(() => uploadSellerLogo({ file }));
                  }}
                />
                <Button
                  size="small"
                  variant="outlined"
                  disabled={busy}
                  data-testid="branding-logo-upload"
                  onClick={() => logoInput.current?.click()}
                >
                  {logoSrc ? t('store.branding.replaceLogo') : t('store.branding.uploadLogo')}
                </Button>
                {logoSrc && (
                  <Button
                    size="small"
                    color="error"
                    disabled={busy}
                    data-testid="branding-logo-remove"
                    onClick={() => void run(() => deleteSellerLogo())}
                  >
                    {t('store.branding.removeLogo')}
                  </Button>
                )}
              </Stack>
            )}
          </Stack>

          <Stack spacing={1}>
            <Typography variant="subtitle2">{t('store.branding.cover')}</Typography>
            {coverSrc ? (
              <Box
                component="img"
                src={apiUrl(coverSrc)}
                alt={t('store.branding.coverAlt', { name: store.tradeName })}
                data-testid="branding-cover-preview"
                sx={{
                  width: '100%',
                  maxWidth: 420,
                  height: 120,
                  borderRadius: 2,
                  objectFit: 'cover',
                  display: 'block',
                  border: 1,
                  borderColor: colors.surface.border,
                  bgcolor: colors.surface.muted,
                }}
              />
            ) : (
              <Box
                data-testid="branding-cover-empty"
                sx={{
                  width: '100%',
                  maxWidth: 420,
                  height: 96,
                  borderRadius: 2,
                  display: 'flex',
                  alignItems: 'center',
                  justifyContent: 'center',
                  bgcolor: colors.surface.muted,
                  color: colors.text.secondary,
                  border: 1,
                  borderColor: colors.surface.border,
                }}
              >
                <Typography variant="body2">{t('store.branding.emptyCover')}</Typography>
              </Box>
            )}
            {editable && (
              <Stack direction="row" spacing={1} flexWrap="wrap" useFlexGap>
                <input
                  ref={coverInput}
                  type="file"
                  accept="image/jpeg,image/png,image/webp"
                  hidden
                  data-testid="branding-cover-input"
                  onChange={(e) => {
                    const file = e.target.files?.[0];
                    e.target.value = '';
                    if (file) void run(() => uploadSellerCover({ file }));
                  }}
                />
                <Button
                  size="small"
                  variant="outlined"
                  disabled={busy}
                  data-testid="branding-cover-upload"
                  onClick={() => coverInput.current?.click()}
                >
                  {coverSrc ? t('store.branding.replaceCover') : t('store.branding.uploadCover')}
                </Button>
                {coverSrc && (
                  <Button
                    size="small"
                    color="error"
                    disabled={busy}
                    data-testid="branding-cover-remove"
                    onClick={() => void run(() => deleteSellerCover())}
                  >
                    {t('store.branding.removeCover')}
                  </Button>
                )}
              </Stack>
            )}
          </Stack>

          {!editable && (
            <Typography variant="caption" color="text.secondary">
              {t('store.branding.readOnly')}
            </Typography>
          )}
          {error && (
            <Alert severity="error" data-testid="branding-error">
              {error}
            </Alert>
          )}
        </Stack>
      </CardContent>
    </Card>
  );
}
