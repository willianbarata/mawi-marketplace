'use client';

import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import Container from '@mui/material/Container';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useQueryClient } from '@tanstack/react-query';
import { t } from '@mawi-market/i18n';
import { PhoneLoginCard, usePhoneSession } from '@mawi-market/ui';
import Tab from '@mui/material/Tab';
import Tabs from '@mui/material/Tabs';
import { useState } from 'react';
import { AccessLogs } from './AccessLogs';
import { Categories } from './Categories';
import { Cities } from './Cities';
import { CouriersAdmin } from './CouriersAdmin';
import { FinanceAdmin } from './FinanceAdmin';
import { PartnersAdmin } from './PartnersAdmin';
import { Refunds } from './Refunds';
import { ReviewModeration } from './ReviewModeration';
import { SellerReview } from './SellerReview';
import { SupportAdmin } from './SupportAdmin';
import { TrustAdmin } from './TrustAdmin';

type Tab = 'stores' | 'cities' | 'categories' | 'reviews' | 'accessLogs' | 'refunds' | 'finance' | 'support' | 'partners' | 'trust' | 'couriers';

const apiUrl = process.env.NEXT_PUBLIC_MARKET_API_URL ?? 'http://localhost:5180';

/** Operação MAWI: verificação de lojas e cidades atendidas (F1-WEB-02). Operador entra pelo telefone; permissões vêm da conta (RN-IDN-03). */
export default function BackofficeHome() {
  const queryClient = useQueryClient();
  const { status, session } = usePhoneSession({ app: 'backoffice', apiUrl });
  const [tab, setTab] = useState<Tab>('stores');
  if (status === 'loading' || !session) return null;

  return (
    <Container maxWidth="md" sx={{ py: 4 }}>
      <Stack direction="row" alignItems="center" justifyContent="space-between" sx={{ mb: 2 }}>
        <Typography variant="h4" component="h1" fontWeight={800}>
          {t('app.backoffice')}
        </Typography>
        {status === 'signedIn' && (
          <Button
            variant="outlined"
            onClick={() => {
              void session.signOut().then(() => queryClient.clear());
            }}
          >
            {t('auth.signOut')}
          </Button>
        )}
      </Stack>
      {status === 'signedIn' ? (
        <>
          <Tabs value={tab} onChange={(_, v: Tab) => setTab(v)} variant="scrollable" allowScrollButtonsMobile sx={{ mb: 2 }}>
            <Tab value="stores" label={t('audit.tabs.stores')} />
            <Tab value="cities" label={t('audit.tabs.cities')} />
            <Tab value="categories" label={t('audit.tabs.categories')} />
            <Tab value="reviews" label={t('reviews.tab')} />
            <Tab value="accessLogs" label={t('audit.tabs.accessLogs')} />
            <Tab value="refunds" label={t('refunds.tab')} />
            <Tab value="finance" label={t('finance.tab')} />
            <Tab value="support" label={t('support.tab')} />
            <Tab value="partners" label={t('partners.tab')} />
            <Tab value="trust" label={t('trust.tab')} />
            <Tab value="couriers" label={t('couriers.tab')} />
          </Tabs>
          {tab === 'stores' && <SellerReview />}
          {tab === 'cities' && <Cities />}
          {tab === 'categories' && <Categories />}
          {tab === 'reviews' && <ReviewModeration />}
          {tab === 'accessLogs' && <AccessLogs />}
          {tab === 'refunds' && <Refunds />}
          {tab === 'finance' && <FinanceAdmin />}
          {tab === 'support' && <SupportAdmin />}
          {tab === 'partners' && <PartnersAdmin />}
          {tab === 'trust' && <TrustAdmin />}
          {tab === 'couriers' && <CouriersAdmin />}
        </>
      ) : (
        <Stack spacing={2}>
          <PhoneLoginCard session={session} apiUrl={apiUrl} />
          {process.env.NODE_ENV !== 'production' && <Alert severity="info">{t('review.demoOperator')}</Alert>}
        </Stack>
      )}
    </Container>
  );
}
