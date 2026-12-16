'use client';

import { useState } from 'react';
import Link from 'next/link';
import Alert from '@mui/material/Alert';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Card from '@mui/material/Card';
import CardContent from '@mui/material/CardContent';
import Chip from '@mui/material/Chip';
import Container from '@mui/material/Container';
import Divider from '@mui/material/Divider';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { ApiError } from '@mawi-market/api-client';
import {
  useConfirmSimulatedAdPayment,
  useCreateAdOrder,
  useGetMyAdStats,
  useGetMyProSubscription,
  useListAdPlans,
  useListMyAdOrders,
} from '@mawi-market/api-client/generated';
import { formatCents } from '@mawi-market/domain-ts';
import { t, type MessageKey } from '@mawi-market/i18n';
import { useWebSession } from '../../WebSession';

export default function ClassifiedsProPage() {
  const { status } = useWebSession();
  const plansQuery = useListAdPlans();
  const subQuery = useGetMyProSubscription({ query: { enabled: status === 'signedIn' } });
  const ordersQuery = useListMyAdOrders({ query: { enabled: status === 'signedIn' } });

  const sub = subQuery.data?.status === 200 ? subQuery.data.data : null;
  const isActive = sub?.isActive ?? false;

  const statsQuery = useGetMyAdStats({ query: { enabled: status === 'signedIn' && isActive } });

  const createMut = useCreateAdOrder();
  const confirmMut = useConfirmSimulatedAdPayment();
  const [notice, setNotice] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);

  if (status === 'loading') return null;

  if (status !== 'signedIn') {
    return (
      <Container maxWidth="sm" sx={{ py: 6 }}>
        <Card variant="outlined">
          <CardContent>
            <Stack spacing={2}>
              <Typography variant="h5" fontWeight={800}>
                {t('ads.proPageTitle')}
              </Typography>
              <Typography color="text.secondary">{t('ads.proPageSubtitle')}</Typography>
              <Button component={Link} href="/entrar?next=/desapega/profissional" variant="contained">
                {t('web.nav.signIn')}
              </Button>
            </Stack>
          </CardContent>
        </Card>
      </Container>
    );
  }

  const plans = plansQuery.data?.status === 200 ? plansQuery.data.data : [];
  const proPlan = plans.find((p) => p.code === 'pro_monthly');
  const proPriceText = formatCents(proPlan?.priceCents ?? 9990);
  const orders = ordersQuery.data?.status === 200 ? ordersQuery.data.data : [];
  const stats = statsQuery.data?.status === 200 ? statsQuery.data.data : null;

  const handleSubscribe = async () => {
    setError(null);
    setNotice(null);
    try {
      const created = await createMut.mutateAsync({ data: { packageCode: 'pro_monthly', listingId: null } });
      if (created.status === 201) {
        await confirmMut.mutateAsync({ orderId: created.data.id });
        setNotice(t('ads.proActivated'));
        await Promise.all([subQuery.refetch(), ordersQuery.refetch()]);
      }
    } catch (err) {
      setError(err instanceof ApiError ? err.message : String(err));
    }
  };

  return (
    <Container maxWidth="md" sx={{ py: { xs: 3, md: 5 } }}>
      <Stack spacing={3}>
        <Box>
          <Button component={Link} href="/desapega" size="small" sx={{ mb: 1 }}>
            ← {t('classifieds.backToList')}
          </Button>
          <Typography variant="h4" component="h1" fontWeight={800}>
            {t('ads.proPageTitle')}
          </Typography>
          <Typography color="text.secondary">{t('ads.proPageSubtitle')}</Typography>
        </Box>

        {error && <Alert severity="error">{error}</Alert>}
        {notice && (
          <Alert severity="success" data-testid="pro-activated-notice">
            {notice}
          </Alert>
        )}

        <Card variant="outlined" data-testid="pro-status-card">
          <CardContent>
            <Stack spacing={2}>
              {isActive && sub?.endsAt ? (
                <>
                  <Stack direction="row" spacing={1} alignItems="center">
                    <Chip color="primary" label={t('ads.proBadge')} />
                    <Typography variant="h6" fontWeight={700} data-testid="pro-active-label">
                      {t('ads.proActiveStatus', { date: new Date(sub.endsAt).toLocaleDateString('pt-BR') })}
                    </Typography>
                  </Stack>
                  <Typography variant="body2" color="text.secondary">
                    {t('ads.proLimitsLabel', {
                      perCat: String(sub.maxPerCategory),
                      total: String(sub.maxTotal),
                    })}
                  </Typography>
                </>
              ) : (
                <Typography color="text.secondary">{t('ads.proInactiveStatus')}</Typography>
              )}

              <Box>
                <Button
                  variant="contained"
                  disabled={createMut.isPending || confirmMut.isPending}
                  onClick={() => void handleSubscribe()}
                  data-testid="pro-subscribe-btn"
                >
                  {isActive
                    ? t('ads.proRenewBtn', { price: proPriceText })
                    : t('ads.proSubscribeBtn', { price: proPriceText })}
                </Button>
              </Box>
            </Stack>
          </CardContent>
        </Card>

        {isActive && (
          <Card variant="outlined" data-testid="pro-stats-panel">
            <CardContent>
              <Stack spacing={2}>
                <Typography variant="h6" fontWeight={700}>
                  {t('ads.statsTitle')}
                </Typography>
                <Stack direction="row" spacing={4}>
                  <Box>
                    <Typography variant="caption" color="text.secondary">
                      {t('ads.statsTotalViews')}
                    </Typography>
                    <Typography variant="h4" fontWeight={800} color="primary">
                      {stats?.totalViews ?? 0}
                    </Typography>
                  </Box>
                  <Box>
                    <Typography variant="caption" color="text.secondary">
                      {t('ads.statsTotalLeads')}
                    </Typography>
                    <Typography variant="h4" fontWeight={800} color="secondary">
                      {stats?.totalLeads ?? 0}
                    </Typography>
                  </Box>
                </Stack>
                {(!stats || stats.listings.length === 0) && (
                  <Typography variant="body2" color="text.secondary">
                    {t('ads.statsEmpty')}
                  </Typography>
                )}
              </Stack>
            </CardContent>
          </Card>
        )}

        <Divider />

        <Stack spacing={1.5} data-testid="pro-orders-list">
          <Typography variant="h5" fontWeight={700}>
            {t('ads.ordersTitle')}
          </Typography>
          {orders.length === 0 ? (
            <Card variant="outlined">
              <CardContent>
                <Typography color="text.secondary">{t('ads.ordersEmpty')}</Typography>
              </CardContent>
            </Card>
          ) : (
            orders.map((order) => (
              <Card key={order.id} variant="outlined" data-testid="ad-order-card">
                <CardContent>
                  <Stack direction={{ xs: 'column', sm: 'row' }} justifyContent="space-between" alignItems={{ sm: 'center' }} spacing={1}>
                    <Box>
                      <Typography variant="subtitle1" fontWeight={700}>
                        {t(`ads.pkg.${order.packageCode}` as MessageKey)}
                      </Typography>
                      <Typography variant="caption" color="text.secondary">
                        {`${order.paymentRef} · ${new Date(order.createdAt).toLocaleDateString('pt-BR')}`}
                      </Typography>
                    </Box>
                    <Stack direction="row" spacing={1} alignItems="center">
                      <Typography variant="subtitle1" fontWeight={800} color="primary">
                        {formatCents(order.priceCents)}
                      </Typography>
                      <Chip
                        size="small"
                        color={order.status === 'active' ? 'success' : 'default'}
                        label={t(`ads.status.${order.status}` as MessageKey)}
                      />
                    </Stack>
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
