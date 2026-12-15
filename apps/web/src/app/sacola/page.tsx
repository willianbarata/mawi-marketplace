'use client';

import { useEffect, useState } from 'react';
import Link from 'next/link';
import { useRouter } from 'next/navigation';
import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import Card from '@mui/material/Card';
import CardContent from '@mui/material/CardContent';
import Chip from '@mui/material/Chip';
import Container from '@mui/material/Container';
import Divider from '@mui/material/Divider';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { ApiError } from '@mawi-market/api-client';
import {
  getGetCartQueryKey,
  getListMyAddressesQueryKey,
  listMyAddresses,
  lookupCep,
  placeOrder,
  quoteCheckout,
  removeCartLine,
  saveMyAddress,
  useGetCart,
  type CartDto,
  type CepResult,
  type CheckoutQuoteDto,
  type PlacedOrderDto,
  type SavedAddressDto,
} from '@mawi-market/api-client/generated';
import { formatCents } from '@mawi-market/domain-ts';
import { t, type MessageKey } from '@mawi-market/i18n';
import { useWebSession } from '../WebSession';

const k = (key: string) => key as MessageKey;
const msgOf = (e: unknown) => (e instanceof ApiError ? e.message : t('common.error'));

/** Sacola e checkout pela web (SPEC-WEB-001 RN-WEB-05, CA-WEB-04). */
export default function CartPage() {
  const router = useRouter();
  const queryClient = useQueryClient();
  const { status } = useWebSession();

  const cart = useGetCart({ query: { enabled: status === 'signedIn', retry: false } });
  const data = cart.data?.status === 200 ? (cart.data.data as CartDto) : undefined;
  const addresses = useQuery({
    queryKey: getListMyAddressesQueryKey(),
    queryFn: async () => (await listMyAddresses()).data as SavedAddressDto[],
    enabled: status === 'signedIn',
    retry: false,
  });

  const [addressId, setAddressId] = useState<string>();
  const [quote, setQuote] = useState<CheckoutQuoteDto>();
  const [method, setMethod] = useState<string>();
  const [notes, setNotes] = useState('');
  const [error, setError] = useState<string>();
  const [busy, setBusy] = useState(false);
  const [showNewAddress, setShowNewAddress] = useState(false);

  const chosen = addressId ?? addresses.data?.[0]?.id;
  const lines = data?.lines ?? [];
  const lineKey = lines.map((l) => `${l.id}:${l.quantity}:${l.totalCents}`).join('|');

  useEffect(() => {
    if (status !== 'signedIn' || !chosen || lines.length === 0) {
      setQuote(undefined);
      return;
    }
    let active = true;
    setError(undefined);
    quoteCheckout({ addressId: chosen })
      .then((r) => {
        if (!active) return;
        const q = r.data as CheckoutQuoteDto;
        setQuote(q);
        setMethod((m) => (m && q.paymentMethods.includes(m) ? m : q.paymentMethods[0]));
      })
      .catch((e: unknown) => {
        if (!active) return;
        setQuote(undefined);
        setError(msgOf(e));
      });
    return () => {
      active = false;
    };
  }, [status, chosen, lineKey, lines.length]);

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
            {t('cart.title')}
          </Typography>
          <Alert severity="info">{t('web.loginRequired')}</Alert>
          <Button component={Link} href="/entrar?next=/sacola" variant="contained" sx={{ alignSelf: 'flex-start' }}>
            {t('web.nav.signIn')}
          </Button>
        </Stack>
      </Container>
    );
  }

  async function place() {
    if (!chosen || !method || !quote) return;
    setBusy(true);
    setError(undefined);
    try {
      const placed = (
        await placeOrder({
          addressId: chosen,
          paymentMethod: method,
          notes: notes.trim() || null,
          expectedTotalCents: quote.totalCents,
        })
      ).data as PlacedOrderDto;
      router.replace(`/pedidos/${placed.id}${placed.priceChanged ? '?priceChanged=1' : ''}`);
      void queryClient.invalidateQueries({ queryKey: getGetCartQueryKey() });
    } catch (e) {
      setError(msgOf(e));
    } finally {
      setBusy(false);
    }
  }

  if (cart.isLoading) {
    return (
      <Container maxWidth="md" sx={{ py: 4 }}>
        <Typography color="text.secondary">{t('common.loading')}</Typography>
      </Container>
    );
  }

  if (!data || lines.length === 0) {
    return (
      <Container maxWidth="md" sx={{ py: 4 }}>
        <Stack spacing={2}>
          <Typography variant="h4" component="h1" fontWeight={800}>
            {t('cart.title')}
          </Typography>
          <Typography color="text.secondary">{t('cart.empty')}</Typography>
          <Button component={Link} href="/#lojas" variant="contained" sx={{ alignSelf: 'flex-start' }}>
            {t('web.storesTitle')}
          </Button>
        </Stack>
      </Container>
    );
  }

  return (
    <Container maxWidth="md" sx={{ py: { xs: 2, md: 4 } }}>
      <Stack spacing={2.5}>
        <Stack direction="row" justifyContent="space-between" alignItems="center" flexWrap="wrap" spacing={1}>
          <Typography variant="h4" component="h1" fontWeight={800}>
            {data.sellerName ?? t('cart.title')}
          </Typography>
          {data.sellerSlug && (
            <Button component={Link} href={`/lojas/${data.sellerSlug}`} size="small">
              {t('web.backToStore')}
            </Button>
          )}
        </Stack>

        <Card variant="outlined">
          <CardContent>
            <Stack divider={<Divider flexItem />} spacing={1.5}>
              {lines.map((line) => (
                <Stack key={line.id} direction="row" justifyContent="space-between" alignItems="center" spacing={1} data-testid="web-cart-line">
                  <Stack spacing={0.25} sx={{ flex: 1 }}>
                    <Typography fontWeight={600}>
                      {`${line.quantity}× ${line.name}${line.secondFlavorName ? ` / ${line.secondFlavorName}` : ''}${line.sizeName ? ` (${line.sizeName})` : ''}`}
                    </Typography>
                    {line.options.length > 0 && (
                      <Typography variant="caption" color="text.secondary">
                        {line.options.join(', ')}
                      </Typography>
                    )}
                    {line.problem && (
                      <Typography variant="caption" color="error">
                        {line.problem}
                      </Typography>
                    )}
                  </Stack>
                  <Typography fontWeight={700}>{line.totalCents != null ? formatCents(line.totalCents) : '—'}</Typography>
                  <Button
                    size="small"
                    aria-label={t('common.delete')}
                    onClick={async () => {
                      await removeCartLine(line.id);
                      await queryClient.invalidateQueries({ queryKey: getGetCartQueryKey() });
                    }}
                  >
                    ✕
                  </Button>
                </Stack>
              ))}
            </Stack>
          </CardContent>
        </Card>

        <Card variant="outlined">
          <CardContent>
            <Stack spacing={1.5}>
              <Stack direction="row" justifyContent="space-between" alignItems="center">
                <Typography variant="h6" fontWeight={700}>
                  {t('web.addressTitle')}
                </Typography>
                <Button size="small" onClick={() => setShowNewAddress((s) => !s)}>
                  {t('web.addAddress')}
                </Button>
              </Stack>

              {(addresses.data ?? []).length === 0 ? (
                <Alert severity="info">{t('web.noAddress')}</Alert>
              ) : (
                <Stack spacing={1}>
                  {(addresses.data ?? []).map((a) => (
                    <Button
                      key={a.id}
                      variant={a.id === chosen ? 'contained' : 'outlined'}
                      sx={{ justifyContent: 'flex-start', textAlign: 'left' }}
                      onClick={() => setAddressId(a.id)}
                      data-testid="web-address-option"
                    >
                      {`${a.label ? `${a.label} · ` : ''}${a.street}, ${a.number} — ${a.district}, ${a.city}/${a.state}`}
                    </Button>
                  ))}
                </Stack>
              )}

              {(showNewAddress || (addresses.data ?? []).length === 0) && (
                <QuickAddressForm
                  onSaved={async () => {
                    setShowNewAddress(false);
                    await queryClient.invalidateQueries({ queryKey: getListMyAddressesQueryKey() });
                  }}
                />
              )}
            </Stack>
          </CardContent>
        </Card>

        {quote && (
          <Card variant="outlined">
            <CardContent>
              <Stack spacing={1.5}>
                <Typography variant="h6" fontWeight={700}>
                  {t('checkout.payment')}
                </Typography>
                <Stack direction="row" spacing={1} flexWrap="wrap" useFlexGap>
                  {quote.paymentMethods.map((m) => (
                    <Chip
                      key={m}
                      clickable
                      color={m === method ? 'primary' : 'default'}
                      variant={m === method ? 'filled' : 'outlined'}
                      label={t(k(`orders.method.${m}`))}
                      onClick={() => setMethod(m)}
                      data-testid={`web-method-${m}`}
                    />
                  ))}
                </Stack>
                <TextField size="small" label={t('cart.notes')} value={notes} onChange={(e) => setNotes(e.target.value)} fullWidth />
                <Divider />
                <Stack spacing={0.5}>
                  <Typography variant="body2" color="text.secondary">
                    {t('orders.subtotal', { value: formatCents(quote.subtotalCents) })} · {t('orders.deliveryFee', { value: formatCents(quote.deliveryFeeCents) })}
                  </Typography>
                  <Typography variant="body2" color="text.secondary">
                    {t('checkout.eta', { minutes: quote.etaMinutes })}
                  </Typography>
                  {quote.minimumOrderCents > 0 && (
                    <Typography variant="caption" color="text.secondary">
                      {t('checkout.minimum', { value: formatCents(quote.minimumOrderCents) })}
                    </Typography>
                  )}
                  {quote.requiresDeliveryCode && (
                    <Typography variant="caption" color="text.secondary">
                      {t('checkout.codeNotice')}
                    </Typography>
                  )}
                </Stack>
                <Button
                  variant="contained"
                  size="large"
                  onClick={() => void place()}
                  disabled={busy || !method}
                  data-testid="web-place-order"
                >
                  {t('checkout.place', { value: formatCents(quote.totalCents) })}
                </Button>
              </Stack>
            </CardContent>
          </Card>
        )}

        {error && <Alert severity="error">{error}</Alert>}
      </Stack>
    </Container>
  );
}

function QuickAddressForm({ onSaved }: { onSaved: () => Promise<void> }) {
  const [zipCode, setZipCode] = useState('');
  const [street, setStreet] = useState('');
  const [number, setNumber] = useState('');
  const [district, setDistrict] = useState('');
  const [city, setCity] = useState('');
  const [state, setState] = useState('');
  const [pin, setPin] = useState<{ latitude: number; longitude: number }>();
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);

  async function searchCep() {
    setErr(undefined);
    try {
      const found = (await lookupCep(zipCode.replace(/\D/g, ''))).data as CepResult;
      setStreet(found.street);
      setDistrict(found.district);
      setCity(found.city);
      setState(found.state);
      if (found.latitude != null && found.longitude != null) setPin({ latitude: found.latitude, longitude: found.longitude });
    } catch (e) {
      setErr(msgOf(e));
    }
  }

  async function save() {
    setBusy(true);
    setErr(undefined);
    try {
      await saveMyAddress({
        label: 'Casa',
        zipCode,
        street,
        number,
        complement: null,
        reference: null,
        district,
        city,
        state,
        latitude: pin?.latitude ?? null,
        longitude: pin?.longitude ?? null,
        confirmFarPin: false,
      });
      await onSaved();
    } catch (e) {
      setErr(msgOf(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Stack spacing={1} sx={{ pt: 1 }}>
      <Stack direction="row" spacing={1}>
        <TextField size="small" label={t('geo.addresses.cep')} value={zipCode} onChange={(e) => setZipCode(e.target.value)} />
        <Button variant="outlined" onClick={() => void searchCep()}>
          {t('geo.addresses.searchCep')}
        </Button>
      </Stack>
      <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1}>
        <TextField size="small" label={t('geo.addresses.street')} value={street} onChange={(e) => setStreet(e.target.value)} fullWidth />
        <TextField size="small" label={t('geo.addresses.number')} value={number} onChange={(e) => setNumber(e.target.value)} sx={{ width: { sm: 140 } }} />
      </Stack>
      <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1}>
        <TextField size="small" label={t('geo.addresses.district')} value={district} onChange={(e) => setDistrict(e.target.value)} fullWidth />
        <TextField size="small" label={t('geo.addresses.city')} value={city} onChange={(e) => setCity(e.target.value)} fullWidth />
        <TextField size="small" label={t('geo.addresses.state')} value={state} onChange={(e) => setState(e.target.value)} sx={{ width: { sm: 90 } }} />
      </Stack>
      {err && <Alert severity="error">{err}</Alert>}
      <Button variant="contained" size="small" onClick={() => void save()} disabled={busy || !street || !number} sx={{ alignSelf: 'flex-start' }}>
        {t('geo.addresses.save')}
      </Button>
    </Stack>
  );
}
