'use client';

import Link from 'next/link';
import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import Card from '@mui/material/Card';
import CardActionArea from '@mui/material/CardActionArea';
import CardContent from '@mui/material/CardContent';
import Chip from '@mui/material/Chip';
import Container from '@mui/material/Container';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useListMyOrders, type OrderDto } from '@mawi-market/api-client/generated';
import { formatCents } from '@mawi-market/domain-ts';
import { t, type MessageKey } from '@mawi-market/i18n';
import { useWebSession } from '../WebSession';

const k = (key: string) => key as MessageKey;

/** Lista de pedidos do consumidor no site MAWI (SPEC-WEB-001). */
export default function MyOrdersPage() {
  const { status } = useWebSession();
  const orders = useListMyOrders({ query: { enabled: status === 'signedIn', retry: false } });
  const list = orders.data?.status === 200 ? (orders.data.data as OrderDto[]) : [];

  if (status === 'loading') {
    return (
      <Container maxWidth="md" sx={{ py: 4 }}>
        <Typography color="text.secondary">{t('common.loading')}</Typography>
      </Container>
    );
  }

  if (status !== 'signedIn') {
    return (
      <Container maxWidth="sm" sx={{ py: 4 }}>
        <Stack spacing={2}>
          <Typography variant="h5" fontWeight={800}>
            {t('web.ordersTitle')}
          </Typography>
          <Alert severity="info">{t('web.loginRequired')}</Alert>
          <Button component={Link} href="/entrar?next=/pedidos" variant="contained" sx={{ alignSelf: 'flex-start' }}>
            {t('web.nav.signIn')}
          </Button>
        </Stack>
      </Container>
    );
  }

  return (
    <Container maxWidth="md" sx={{ py: { xs: 2, md: 4 } }}>
      <Stack spacing={2}>
        <Typography variant="h4" component="h1" fontWeight={800}>
          {t('web.ordersTitle')}
        </Typography>
        {orders.isLoading && <Typography color="text.secondary">{t('common.loading')}</Typography>}
        {!orders.isLoading && list.length === 0 && <Typography color="text.secondary">{t('web.ordersEmpty')}</Typography>}
        {list.map((o) => (
          <Card key={o.id} variant="outlined">
            <CardActionArea component={Link} href={`/pedidos/${o.id}`}>
              <CardContent>
                <Stack direction="row" justifyContent="space-between" alignItems="center" spacing={1}>
                  <Stack spacing={0.25}>
                    <Typography fontWeight={700}>
                      {o.sellerName} · {t('orders.number', { number: o.number })}
                    </Typography>
                    <Typography variant="caption" color="text.secondary">
                      {new Date(o.placedAt).toLocaleString('pt-BR')} · {formatCents(o.totalCents)}
                    </Typography>
                  </Stack>
                  <Chip size="small" label={t(k(`orders.status.${o.status}`))} />
                </Stack>
              </CardContent>
            </CardActionArea>
          </Card>
        ))}
      </Stack>
    </Container>
  );
}
