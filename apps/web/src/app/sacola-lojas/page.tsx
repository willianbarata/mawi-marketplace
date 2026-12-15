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
  getGetMarketCartQueryKey,
  getListMyAddressesQueryKey,
  listMyAddresses,
  placeMarketCheckout,
  quoteMarketCheckout,
  removeMarketCartLine,
  setMarketCartFulfillment,
  useGetMarketCart,
  type MarketCartDto,
  type MarketCheckoutQuoteDto,
  type PlacedCheckoutDto,
  type SavedAddressDto,
} from '@mawi-market/api-client/generated';
import { formatCents } from '@mawi-market/domain-ts';
import { t, type MessageKey } from '@mawi-market/i18n';
import { useWebSession } from '../WebSession';

const k = (key: string) => key as MessageKey;
const msgOf = (e: unknown) => (e instanceof ApiError ? e.message : t('common.error'));

/** Sacola multi-loja e checkout único com split (SPEC-MKT-001). */
export default function MarketCartPage() {
  const router = useRouter();
  const queryClient = useQueryClient();
  const { status } = useWebSession();

  const cart = useGetMarketCart({ query: { enabled: status === 'signedIn', retry: false } });
  const data = cart.data?.status === 200 ? (cart.data.data as MarketCartDto) : undefined;
  const addresses = useQuery({
    queryKey: getListMyAddressesQueryKey(),
    queryFn: async () => (await listMyAddresses()).data as SavedAddressDto[],
    enabled: status === 'signedIn',
    retry: false,
  });

  const [addressId, setAddressId] = useState<string>();
  const [quote, setQuote] = useState<MarketCheckoutQuoteDto>();
  const [method, setMethod] = useState<string>('pix');
  const [notes, setNotes] = useState('');
  const [error, setError] = useState<string>();
  const [busy, setBusy] = useState(false);

  const chosen = addressId ?? addresses.data?.[0]?.id;
  const groups = data?.groups ?? [];
  const cartKey = groups
    .map((g) => `${g.sellerId}:${g.fulfillmentMode}:${g.lines.map((l) => `${l.id}:${l.quantity}`).join(',')}`)
    .join('|');
  const anyDelivery = groups.some((g) => g.fulfillmentMode === 'delivery');

  useEffect(() => {
    if (status !== 'signedIn' || groups.length === 0) {
      setQuote(undefined);
      return;
    }
    let active = true;
    setError(undefined);
    quoteMarketCheckout({ addressId: anyDelivery ? (chosen ?? null) : null })
      .then((r) => {
        if (!active) return;
        const q = r.data as MarketCheckoutQuoteDto;
        setQuote(q);
        setMethod((m) => (m && q.paymentMethods.includes(m) ? m : (q.paymentMethods[0] ?? 'pix')));
      })
      .catch((e: unknown) => {
        if (!active) return;
        setQuote(undefined);
        setError(msgOf(e));
      });
    return () => {
      active = false;
    };
  }, [status, chosen, cartKey, groups.length, anyDelivery]);

  if (status === 'loading' || (status === 'signedIn' && cart.isLoading)) {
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
            {t('market.cartTitle')}
          </Typography>
          <Alert severity="info">{t('web.loginRequired')}</Alert>
          <Button component={Link} href="/entrar?next=/sacola-lojas" variant="contained" sx={{ alignSelf: 'flex-start' }}>
            {t('web.nav.signIn')}
          </Button>
        </Stack>
      </Container>
    );
  }

  if (!data || groups.length === 0) {
    return (
      <Container maxWidth="md" sx={{ py: 4 }}>
        <Stack spacing={2}>
          <Typography variant="h4" component="h1" fontWeight={800}>
            {t('market.cartTitle')}
          </Typography>
          <Typography color="text.secondary">{t('market.cartEmpty')}</Typography>
          <Button component={Link} href="/#lojas" variant="contained" sx={{ alignSelf: 'flex-start' }}>
            {t('web.storesTitle')}
          </Button>
        </Stack>
      </Container>
    );
  }

  async function toggleFulfillment(sellerId: string, mode: 'delivery' | 'pickup') {
    setError(undefined);
    try {
      await setMarketCartFulfillment(sellerId, { fulfillmentMode: mode });
      await queryClient.invalidateQueries({ queryKey: getGetMarketCartQueryKey() });
    } catch (e) {
      setError(msgOf(e));
    }
  }

  async function removeLine(lineId: string) {
    setError(undefined);
    try {
      await removeMarketCartLine(lineId);
      await queryClient.invalidateQueries({ queryKey: getGetMarketCartQueryKey() });
    } catch (e) {
      setError(msgOf(e));
    }
  }

  async function place() {
    if (!quote || !quote.canPlace) return;
    setBusy(true);
    setError(undefined);
    try {
      const placed = (
        await placeMarketCheckout({
          addressId: quote.requiresAddress ? (chosen ?? null) : null,
          paymentMethod: method,
          notes: notes.trim() || null,
        })
      ).data as PlacedCheckoutDto;
      router.replace(`/checkouts/${placed.checkoutId}`);
      void queryClient.invalidateQueries({ queryKey: getGetMarketCartQueryKey() });
    } catch (e) {
      setError(msgOf(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Container maxWidth="md" sx={{ py: { xs: 2, md: 4 } }}>
      <Stack spacing={2.5}>
        <Stack direction="row" justifyContent="space-between" alignItems="center" flexWrap="wrap" spacing={1}>
          <Typography variant="h4" component="h1" fontWeight={800}>
            {t('market.cartTitle')}
          </Typography>
          <Chip
            size="small"
            color="primary"
            variant="outlined"
            label={t('market.cartSummary', { stores: data.storeCount, items: data.itemCount })}
            data-testid="market-cart-summary"
          />
        </Stack>

        {groups.map((group) => {
          const groupQuote = quote?.groups.find((g) => g.sellerId === group.sellerId);
          return (
            <Card key={group.sellerId} variant="outlined" data-testid="market-cart-group">
              <CardContent>
                <Stack spacing={1.5}>
                  <Stack direction="row" justifyContent="space-between" alignItems="center" flexWrap="wrap" spacing={1}>
                    <Typography variant="h6" fontWeight={700}>
                      {group.sellerName ?? group.sellerId}
                    </Typography>
                    <Stack direction="row" spacing={1}>
                      {(['delivery', 'pickup'] as const).map((mode) => (
                        <Chip
                          key={mode}
                          size="small"
                          clickable
                          color={group.fulfillmentMode === mode ? 'primary' : 'default'}
                          variant={group.fulfillmentMode === mode ? 'filled' : 'outlined'}
                          label={t(k(`market.fulfillment.${mode}`))}
                          onClick={() => void toggleFulfillment(group.sellerId, mode)}
                          data-testid={`fulfillment-${group.sellerId}-${mode}`}
                        />
                      ))}
                    </Stack>
                  </Stack>

                  <Stack divider={<Divider flexItem />} spacing={1}>
                    {group.lines.map((line) => (
                      <Stack key={line.id} direction="row" justifyContent="space-between" alignItems="center" spacing={1} data-testid="market-cart-line">
                        <Stack spacing={0.25} sx={{ flex: 1 }}>
                          <Typography fontWeight={600}>
                            {`${line.quantity}× ${line.name}${line.variantName ? ` (${line.variantName})` : ''}`}
                          </Typography>
                          {line.problem && (
                            <Typography variant="caption" color="error">
                              {line.problem}
                            </Typography>
                          )}
                        </Stack>
                        <Typography fontWeight={700}>{line.totalCents != null ? formatCents(line.totalCents) : '—'}</Typography>
                        <Button size="small" aria-label={t('common.delete')} onClick={() => void removeLine(line.id)}>
                          ✕
                        </Button>
                      </Stack>
                    ))}
                  </Stack>

                  <Divider />
                  <Stack direction="row" justifyContent="space-between" alignItems="center" flexWrap="wrap" spacing={1}>
                    <Typography variant="body2" color="text.secondary">
                      {t('orders.subtotal', { value: formatCents(groupQuote?.subtotalCents ?? group.subtotalCents) })} ·{' '}
                      {group.fulfillmentMode === 'pickup'
                        ? t('market.pickupFree')
                        : t('orders.deliveryFee', { value: formatCents(groupQuote?.deliveryFeeCents ?? 0) })}
                    </Typography>
                    {groupQuote && (
                      <Typography variant="subtitle2" fontWeight={700}>
                        {t('orders.total', { value: formatCents(groupQuote.totalCents) })}
                      </Typography>
                    )}
                  </Stack>

                  {groupQuote?.problem && <Alert severity="warning">{groupQuote.problem}</Alert>}
                </Stack>
              </CardContent>
            </Card>
          );
        })}

        <Card variant="outlined">
          <CardContent>
            <Stack spacing={1.5}>
              <Typography variant="h6" fontWeight={700}>
                {t('web.addressTitle')}
              </Typography>
              {!anyDelivery ? (
                <Alert severity="info">{t('market.addressOptional')}</Alert>
              ) : (addresses.data ?? []).length === 0 ? (
                <Alert severity="warning">{t('web.noAddress')}</Alert>
              ) : (
                <Stack spacing={1}>
                  {(addresses.data ?? []).map((a) => (
                    <Button
                      key={a.id}
                      variant={a.id === chosen ? 'contained' : 'outlined'}
                      sx={{ justifyContent: 'flex-start', textAlign: 'left' }}
                      onClick={() => setAddressId(a.id)}
                      data-testid="market-address-option"
                    >
                      {`${a.label ? `${a.label} · ` : ''}${a.street}, ${a.number} — ${a.district}, ${a.city}/${a.state}`}
                    </Button>
                  ))}
                </Stack>
              )}
            </Stack>
          </CardContent>
        </Card>

        {quote && (
          <Card variant="outlined">
            <CardContent>
              <Stack spacing={1.5}>
                <Typography variant="h6" fontWeight={700}>
                  {t('market.singlePaymentTitle')}
                </Typography>
                <Typography variant="body2" color="text.secondary">
                  {t('market.singlePaymentHelp')}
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
                      data-testid={`market-method-${m}`}
                    />
                  ))}
                </Stack>
                <TextField size="small" label={t('cart.notes')} value={notes} onChange={(e) => setNotes(e.target.value)} fullWidth />
                <Divider />
                <Typography variant="body2" color="text.secondary">
                  {t('orders.subtotal', { value: formatCents(quote.subtotalCents) })} ·{' '}
                  {t('orders.deliveryFee', { value: formatCents(quote.deliveryFeeCents) })}
                </Typography>
                <Button
                  variant="contained"
                  size="large"
                  onClick={() => void place()}
                  disabled={busy || !quote.canPlace || !method}
                  data-testid="market-place-checkout"
                >
                  {t('market.placeCheckout', { value: formatCents(quote.totalCents) })}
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
