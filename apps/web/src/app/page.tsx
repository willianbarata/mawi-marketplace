import Link from 'next/link';
import Box from '@mui/material/Box';
import Card from '@mui/material/Card';
import CardActionArea from '@mui/material/CardActionArea';
import CardContent from '@mui/material/CardContent';
import Chip from '@mui/material/Chip';
import Container from '@mui/material/Container';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { colors } from '@mawi-market/tokens';
import { t, type MessageKey } from '@mawi-market/i18n';
import { fetchPublicSellers, PUBLIC_API_URL } from '../lib/server-api';
import { resolvePublicUrl } from '../lib/seo';
import { DeliveryCategories } from './DeliveryCategories';

function initialsOf(name: string): string {
  return name
    .trim()
    .split(/\s+/)
    .slice(0, 2)
    .map((p) => p[0]?.toUpperCase() ?? '')
    .join('');
}

export const dynamic = 'force-dynamic';

// Ordem das verticais: ADR-006 (Entrega → Lojas → Desapega).
const verticals: { key: 'delivery' | 'stores' | 'classifieds'; description: MessageKey }[] = [
  { key: 'delivery', description: 'home.delivery' },
  { key: 'stores', description: 'home.stores' },
  { key: 'classifieds', description: 'home.classifieds' },
];

export default async function HomePage() {
  const sellers = await fetchPublicSellers();

  return (
    <Container maxWidth="md" sx={{ py: { xs: 3, md: 6 } }}>
      <Typography variant="h3" component="h1" fontWeight={800} color="primary">
        {t('app.name')}
      </Typography>
      <Typography variant="h6" color="text.secondary" sx={{ mb: 3 }}>
        {t('home.headline')}
      </Typography>
      <Stack spacing={2} sx={{ mb: 4 }}>
        {verticals.map((v) => (
          <Card key={v.key} variant="outlined">
            <CardContent sx={{ display: 'flex', gap: 2, alignItems: 'center' }}>
              <Box sx={{ width: 8, alignSelf: 'stretch', borderRadius: 1, bgcolor: colors.vertical[v.key] }} />
              <Box>
                <Typography variant="h6" component="h2" fontWeight={700}>
                  {t(`verticals.${v.key}`)}
                </Typography>
                <Typography color="text.secondary">{t(v.description)}</Typography>
                {v.key === 'delivery' && <DeliveryCategories />}
              </Box>
            </CardContent>
          </Card>
        ))}
      </Stack>

      <Box component="section" id="lojas">
        <Typography variant="h5" component="h2" fontWeight={800} sx={{ mb: 2 }}>
          {t('web.storesTitle')}
        </Typography>
        {sellers.length === 0 ? (
          <Typography color="text.secondary">{t('web.storesEmpty')}</Typography>
        ) : (
          <Stack spacing={1.5}>
            {sellers.map((s) => {
              const coverSrc = resolvePublicUrl(PUBLIC_API_URL, s.coverThumbUrl ?? s.coverUrl);
              const logoSrc = resolvePublicUrl(PUBLIC_API_URL, s.logoThumbUrl ?? s.logoUrl);
              return (
                <Card key={s.slug} variant="outlined" data-testid="home-store-card" sx={{ overflow: 'hidden' }}>
                  <CardActionArea component={Link} href={`/lojas/${s.slug}`}>
                    {coverSrc && (
                      <Box
                        component="img"
                        src={coverSrc}
                        alt={t('store.branding.coverAlt', { name: s.tradeName })}
                        data-testid="home-store-cover"
                        sx={{ width: '100%', height: 112, objectFit: 'cover', display: 'block', bgcolor: colors.surface.muted }}
                      />
                    )}
                    <CardContent>
                      <Stack direction="row" justifyContent="space-between" alignItems="center" spacing={1.5}>
                        <Stack direction="row" spacing={1.5} alignItems="center">
                          {logoSrc ? (
                            <Box
                              component="img"
                              src={logoSrc}
                              alt={t('store.branding.logoAlt', { name: s.tradeName })}
                              data-testid="home-store-logo"
                              sx={{
                                width: 48,
                                height: 48,
                                borderRadius: 1.5,
                                objectFit: 'cover',
                                flexShrink: 0,
                                border: 1,
                                borderColor: colors.surface.border,
                                bgcolor: colors.surface.muted,
                              }}
                            />
                          ) : (
                            <Box
                              aria-hidden="true"
                              sx={{
                                width: 48,
                                height: 48,
                                borderRadius: 1.5,
                                flexShrink: 0,
                                display: 'flex',
                                alignItems: 'center',
                                justifyContent: 'center',
                                bgcolor: colors.surface.muted,
                                color: colors.brand.main,
                                fontWeight: 800,
                              }}
                            >
                              {initialsOf(s.tradeName)}
                            </Box>
                          )}
                          <Box>
                            <Typography variant="h6" component="h3" fontWeight={700}>
                              {s.tradeName}
                            </Typography>
                            {(s.district || s.city) && (
                              <Typography variant="body2" color="text.secondary">
                                {[s.district, s.city && s.state ? `${s.city}/${s.state}` : s.city].filter(Boolean).join(' · ')}
                              </Typography>
                            )}
                          </Box>
                        </Stack>
                        <Chip
                          size="small"
                          label={t(`storeStatus.${s.status.state}` as MessageKey)}
                          color={s.status.state === 'open' ? 'success' : 'default'}
                        />
                      </Stack>
                    </CardContent>
                  </CardActionArea>
                </Card>
              );
            })}
          </Stack>
        )}
      </Box>
    </Container>
  );
}
