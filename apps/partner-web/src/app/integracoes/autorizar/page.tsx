'use client';

import { Suspense, useEffect, useState } from 'react';
import { useSearchParams } from 'next/navigation';
import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import Card from '@mui/material/Card';
import CardContent from '@mui/material/CardContent';
import Chip from '@mui/material/Chip';
import Container from '@mui/material/Container';
import MenuItem from '@mui/material/MenuItem';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { ApiError } from '@mawi-market/api-client';
import {
  authorizePartnerOAuth,
  useListMySellers,
  usePreviewPartnerOAuthConsent,
  type MySellerDto,
} from '@mawi-market/api-client/generated';
import { t, type MessageKey } from '@mawi-market/i18n';
import { PhoneLoginCard } from '@mawi-market/ui';
import { apiUrl } from '../../DemoLogin';
import { usePartnerSession } from '../../PhoneLogin';
import { setCurrentSellerId } from '../../StorePortal';

const k = (key: string) => key as MessageKey;

function messageOf(error: unknown): string {
  return error instanceof ApiError ? (error.problem.detail ?? error.message) : t('common.error');
}

function ConsentContent() {
  const params = useSearchParams();
  const { status, session } = usePartnerSession();
  const clientId = params.get('client_id') ?? '';
  const redirectUri = params.get('redirect_uri') ?? '';
  const scope = params.get('scope') ?? undefined;
  const state = params.get('state') ?? undefined;
  const codeChallenge = params.get('code_challenge') ?? '';
  const codeChallengeMethod = params.get('code_challenge_method') ?? '';
  const preferredSellerId = params.get('seller_id') ?? undefined;

  const missingParams = !clientId || !redirectUri || !codeChallenge || codeChallengeMethod !== 'S256';

  if (status === 'loading' || !session) return null;

  if (status !== 'signedIn') {
    return (
      <Container maxWidth="sm" sx={{ py: 4 }}>
        <Stack spacing={2}>
          <Typography variant="h5" component="h1" fontWeight={800}>
            {t('partners.oauth.title')}
          </Typography>
          <Alert severity="info">{t('partners.oauth.loginRequired')}</Alert>
          <PhoneLoginCard session={session} apiUrl={apiUrl} />
        </Stack>
      </Container>
    );
  }

  if (missingParams) {
    return (
      <Container maxWidth="sm" sx={{ py: 4 }}>
        <Alert severity="error">{t('partners.oauth.missingParams')}</Alert>
      </Container>
    );
  }

  return (
    <SignedInConsent
      clientId={clientId}
      redirectUri={redirectUri}
      scope={scope}
      state={state}
      codeChallenge={codeChallenge}
      codeChallengeMethod={codeChallengeMethod}
      preferredSellerId={preferredSellerId}
    />
  );
}

function SignedInConsent(props: {
  clientId: string;
  redirectUri: string;
  scope?: string;
  state?: string;
  codeChallenge: string;
  codeChallengeMethod: string;
  preferredSellerId?: string;
}) {
  const sellersQuery = useListMySellers();
  const list = ((sellersQuery.data?.data as MySellerDto[] | undefined) ?? []).filter(
    (s) => s.role === 'owner' || s.role === 'manager',
  );
  const [chosen, setChosen] = useState<string | undefined>(props.preferredSellerId);
  const sellerId = list.some((s) => s.id === chosen) ? chosen : list[0]?.id;

  useEffect(() => {
    setCurrentSellerId(sellerId);
  }, [sellerId]);
  if (sellerId) {
    setCurrentSellerId(sellerId);
  }

  const previewQuery = usePreviewPartnerOAuthConsent(
    {
      clientId: props.clientId,
      redirectUri: props.redirectUri,
      scope: props.scope,
      state: props.state,
      codeChallenge: props.codeChallenge,
      codeChallengeMethod: props.codeChallengeMethod,
    },
    { query: { enabled: Boolean(sellerId) } },
  );

  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string>();
  const [redirecting, setRedirecting] = useState(false);

  if (sellersQuery.isLoading) return null;

  if (list.length === 0) {
    return (
      <Container maxWidth="sm" sx={{ py: 4 }}>
        <Alert severity="warning">{t('partners.oauth.noStores')}</Alert>
      </Container>
    );
  }

  const preview = previewQuery.data?.status === 200 ? previewQuery.data.data : undefined;

  async function approve() {
    setBusy(true);
    setError(undefined);
    try {
      const res = await authorizePartnerOAuth({
        clientId: props.clientId,
        redirectUri: props.redirectUri,
        scope: props.scope ?? null,
        state: props.state ?? null,
        codeChallenge: props.codeChallenge,
        codeChallengeMethod: props.codeChallengeMethod,
      });
      if (res.status === 200) {
        setRedirecting(true);
        window.location.assign(res.data.redirectUrl);
      }
    } catch (e) {
      setError(messageOf(e));
      setBusy(false);
    }
  }

  function deny() {
    const sep = props.redirectUri.includes('?') ? '&' : '?';
    const target = `${props.redirectUri}${sep}error=access_denied${props.state ? `&state=${encodeURIComponent(props.state)}` : ''}`;
    window.location.assign(target);
  }

  return (
    <Container maxWidth="sm" sx={{ py: 4 }}>
      <Card variant="outlined" data-testid="oauth-consent-card">
        <CardContent>
          <Stack spacing={2}>
            <Typography variant="h5" component="h1" fontWeight={800}>
              {t('partners.oauth.title')}
            </Typography>
            <TextField
              select
              label={t('partners.oauth.storeSelect')}
              value={sellerId ?? ''}
              onChange={(e) => setChosen(e.target.value)}
              size="small"
              fullWidth
            >
              {list.map((s) => (
                <MenuItem key={s.id} value={s.id}>
                  {s.tradeName}
                </MenuItem>
              ))}
            </TextField>

            {previewQuery.isError && <Alert severity="error">{messageOf(previewQuery.error)}</Alert>}
            {preview && (
              <>
                <Typography>
                  {t('partners.oauth.wantsAccess', { app: preview.applicationName })}
                </Typography>
                {preview.applicationDescription && (
                  <Typography variant="body2" color="text.secondary">
                    {preview.applicationDescription}
                  </Typography>
                )}
                {preview.alreadyConnected && <Alert severity="info">{t('partners.oauth.alreadyConnected')}</Alert>}
                <Stack direction="row" spacing={0.75} flexWrap="wrap" useFlexGap>
                  {preview.scopes.map((s) => (
                    <Chip key={s} label={t(k(`partners.scopes.${s}`))} color="primary" variant="outlined" />
                  ))}
                </Stack>
                {redirecting ? (
                  <Alert severity="success">{t('partners.oauth.redirecting')}</Alert>
                ) : (
                  <Stack direction="row" spacing={1.5}>
                    <Button variant="contained" disabled={busy} data-testid="oauth-approve-btn" onClick={() => void approve()}>
                      {t('partners.oauth.approve')}
                    </Button>
                    <Button variant="outlined" disabled={busy} onClick={deny}>
                      {t('partners.oauth.deny')}
                    </Button>
                  </Stack>
                )}
              </>
            )}
            {error && <Alert severity="error">{error}</Alert>}
          </Stack>
        </CardContent>
      </Card>
    </Container>
  );
}

export default function PartnerOAuthAuthorizePage() {
  return (
    <Suspense fallback={null}>
      <ConsentContent />
    </Suspense>
  );
}
