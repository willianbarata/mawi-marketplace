'use client';

import { Suspense, useEffect } from 'react';
import { useRouter, useSearchParams } from 'next/navigation';
import Container from '@mui/material/Container';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { t } from '@mawi-market/i18n';
import { PhoneLoginCard } from '@mawi-market/ui';
import { safeNextPath } from '../../lib/seo';
import { useWebSession } from '../WebSession';

function LoginInner() {
  const router = useRouter();
  const searchParams = useSearchParams();
  const { status, session, apiUrl } = useWebSession();
  const next = safeNextPath(searchParams.get('next'));

  useEffect(() => {
    if (status === 'signedIn') {
      router.replace(next);
    }
  }, [status, next, router]);

  if (!session) return null;

  return (
    <Container maxWidth="sm" sx={{ py: { xs: 3, md: 6 } }}>
      <Stack spacing={2}>
        <Typography variant="h4" component="h1" fontWeight={800}>
          {t('web.loginTitle')}
        </Typography>
        <Typography color="text.secondary">{t('web.loginHelp')}</Typography>
        <PhoneLoginCard session={session} apiUrl={apiUrl} />
      </Stack>
    </Container>
  );
}

/** Login por celular do consumidor no site MAWI (SPEC-WEB-001). */
export default function SignInPage() {
  return (
    <Suspense>
      <LoginInner />
    </Suspense>
  );
}
