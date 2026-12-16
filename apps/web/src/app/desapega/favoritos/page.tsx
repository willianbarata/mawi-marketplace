'use client';

import Link from 'next/link';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Card from '@mui/material/Card';
import CardContent from '@mui/material/CardContent';
import Chip from '@mui/material/Chip';
import Container from '@mui/material/Container';
import Divider from '@mui/material/Divider';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import {
  useDeleteSavedSearchAlert,
  useListMyFavoriteListings,
  useListMySavedSearchAlerts,
  useRemoveListingFavorite,
} from '@mawi-market/api-client/generated';
import { formatCents } from '@mawi-market/domain-ts';
import { t } from '@mawi-market/i18n';
import { useWebSession } from '../../WebSession';

export default function ClassifiedsFavoritesPage() {
  const { status } = useWebSession();
  const favsQuery = useListMyFavoriteListings({ query: { enabled: status === 'signedIn' } });
  const alertsQuery = useListMySavedSearchAlerts({ query: { enabled: status === 'signedIn' } });
  const removeFavMut = useRemoveListingFavorite();
  const deleteAlertMut = useDeleteSavedSearchAlert();

  if (status === 'loading') return null;

  if (status !== 'signedIn') {
    return (
      <Container maxWidth="sm" sx={{ py: 6 }}>
        <Card variant="outlined">
          <CardContent>
            <Stack spacing={2}>
              <Typography variant="h5" fontWeight={700}>
                {t('classifiedsSearch.favoritesTitle')}
              </Typography>
              <Typography color="text.secondary">{t('classifiedsSearch.loginForAlert')}</Typography>
              <Button component={Link} href="/entrar?next=/desapega/favoritos" variant="contained">
                {t('web.nav.signIn')}
              </Button>
            </Stack>
          </CardContent>
        </Card>
      </Container>
    );
  }

  const favorites = favsQuery.data?.status === 200 ? favsQuery.data.data : [];
  const alerts = alertsQuery.data?.status === 200 ? alertsQuery.data.data : [];

  return (
    <Container maxWidth="md" sx={{ py: { xs: 3, md: 5 } }}>
      <Stack spacing={3}>
        <Box>
          <Button component={Link} href="/desapega" size="small" sx={{ mb: 1 }}>
            ← {t('classifieds.backToList')}
          </Button>
          <Typography variant="h4" component="h1" fontWeight={800}>
            {t('classifiedsSearch.favoritesTitle')}
          </Typography>
          <Typography color="text.secondary">{t('classifiedsSearch.favoritesSubtitle')}</Typography>
        </Box>

        <Stack spacing={1.5}>
          {favorites.length === 0 ? (
            <Card variant="outlined">
              <CardContent>
                <Typography color="text.secondary">{t('classifiedsSearch.favoritesEmpty')}</Typography>
              </CardContent>
            </Card>
          ) : (
            favorites.map((item) => (
              <Card key={item.id} variant="outlined" data-testid="favorite-item-card">
                <CardContent>
                  <Stack
                    direction={{ xs: 'column', sm: 'row' }}
                    justifyContent="space-between"
                    alignItems={{ sm: 'center' }}
                    spacing={1.5}
                  >
                    <Box>
                      <Typography variant="subtitle1" fontWeight={700}>
                        <Link href={`/desapega/${item.slug}`} style={{ textDecoration: 'none', color: 'inherit' }}>
                          {item.title}
                        </Link>
                      </Typography>
                      <Typography variant="body2" color="primary" fontWeight={700}>
                        {item.priceCents != null ? formatCents(item.priceCents) : t('classifieds.priceToAgree')}
                      </Typography>
                      <Typography variant="caption" color="text.secondary">
                        {`${item.district} · ${item.city}/${item.state}`}
                      </Typography>
                    </Box>
                    <Stack direction="row" spacing={1}>
                      <Button component={Link} href={`/desapega/${item.slug}`} size="small" variant="outlined">
                        {t('classifieds.mine.viewPublic')}
                      </Button>
                      <Button
                        size="small"
                        color="error"
                        disabled={removeFavMut.isPending}
                        onClick={async () => {
                          await removeFavMut.mutateAsync({ listingId: item.id });
                          await favsQuery.refetch();
                        }}
                      >
                        {t('classifiedsSearch.removeFavoriteBtn')}
                      </Button>
                    </Stack>
                  </Stack>
                </CardContent>
              </Card>
            ))
          )}
        </Stack>

        <Divider />

        <Stack spacing={1.5}>
          <Typography variant="h5" fontWeight={700}>
            {t('classifiedsSearch.alertsTitle')}
          </Typography>

          {alerts.length === 0 ? (
            <Card variant="outlined">
              <CardContent>
                <Typography color="text.secondary">{t('classifiedsSearch.alertsEmpty')}</Typography>
              </CardContent>
            </Card>
          ) : (
            alerts.map((alert) => (
              <Card key={alert.id} variant="outlined" data-testid="saved-alert-card">
                <CardContent>
                  <Stack
                    direction={{ xs: 'column', sm: 'row' }}
                    justifyContent="space-between"
                    alignItems={{ sm: 'center' }}
                    spacing={1.5}
                  >
                    <Stack spacing={0.5}>
                      <Typography variant="subtitle1" fontWeight={700}>
                        {alert.name}
                      </Typography>
                      <Stack direction="row" spacing={0.75} flexWrap="wrap" useFlexGap>
                        {alert.queryText && <Chip size="small" label={alert.queryText} variant="outlined" />}
                        {alert.maxPriceCents != null && (
                          <Chip
                            size="small"
                            label={t('classifiedsSearch.alertCriteriaPrice', { max: formatCents(alert.maxPriceCents) })}
                            variant="outlined"
                          />
                        )}
                        {alert.city && <Chip size="small" label={alert.city} variant="outlined" />}
                      </Stack>
                    </Stack>
                    <Button
                      size="small"
                      color="error"
                      disabled={deleteAlertMut.isPending}
                      onClick={async () => {
                        await deleteAlertMut.mutateAsync({ alertId: alert.id });
                        await alertsQuery.refetch();
                      }}
                      data-testid="delete-alert-btn"
                    >
                      {t('classifiedsSearch.alertDeleteBtn')}
                    </Button>
                  </Stack>
                </CardContent>
              </Card>
            ))
          )}
        </Stack>
      </Stack>
    </Container>
  );
}
