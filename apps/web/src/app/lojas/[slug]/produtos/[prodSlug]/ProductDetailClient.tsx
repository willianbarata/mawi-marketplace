'use client';

import { useState } from 'react';
import Link from 'next/link';
import { useRouter } from 'next/navigation';
import Alert from '@mui/material/Alert';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Card from '@mui/material/Card';
import CardContent from '@mui/material/CardContent';
import Chip from '@mui/material/Chip';
import Divider from '@mui/material/Divider';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { useQueryClient } from '@tanstack/react-query';
import { ApiError, apiUrl } from '@mawi-market/api-client';
import {
  getGetMarketCartQueryKey,
  putMarketCartLine,
  subscribeStockAlert,
} from '@mawi-market/api-client/generated';
import { formatCents } from '@mawi-market/domain-ts';
import { t } from '@mawi-market/i18n';
import { colors } from '@mawi-market/tokens';
import type { PublicProduct, PublicSellerDetail } from '../../../../../lib/server-api';
import { useWebSession } from '../../../../WebSession';

export function ProductDetailClient({
  seller,
  product,
  storeOpen,
}: {
  seller: PublicSellerDetail;
  product: PublicProduct;
  storeOpen: boolean;
}) {
  const router = useRouter();
  const queryClient = useQueryClient();
  const { status } = useWebSession();

  const defaultVariant = product.variants.find((v) => !v.soldOut) ?? product.variants[0];
  const [selectedVariantId, setSelectedVariantId] = useState<string>(defaultVariant?.id ?? '');
  const [quantity, setQuantity] = useState(1);
  const [busy, setBusy] = useState(false);
  const [notice, setNotice] = useState<{ ok: boolean; text: string; added?: boolean }>();

  const variant = product.variants.find((v) => v.id === selectedVariantId) ?? defaultVariant;
  const maxQty = variant ? Math.max(1, Math.min(50, variant.availableStock)) : 1;

  async function addToMarketCart() {
    if (!variant) return;
    if (status !== 'signedIn') {
      router.push(`/entrar?next=${encodeURIComponent(`/lojas/${seller.slug}/produtos/${product.slug}`)}`);
      return;
    }

    setBusy(true);
    setNotice(undefined);
    try {
      await putMarketCartLine({ lineId: null, productId: product.id, variantId: variant.id, quantity });
      await queryClient.invalidateQueries({ queryKey: getGetMarketCartQueryKey() });
      setNotice({ ok: true, text: t('market.addedToMarketCart'), added: true });
    } catch (e) {
      setNotice({ ok: false, text: e instanceof ApiError ? e.message : t('common.error') });
    } finally {
      setBusy(false);
    }
  }

  async function notifyStock() {
    if (!variant) return;
    if (status !== 'signedIn') {
      router.push(`/entrar?next=${encodeURIComponent(`/lojas/${seller.slug}/produtos/${product.slug}`)}`);
      return;
    }

    setBusy(true);
    setNotice(undefined);
    try {
      await subscribeStockAlert({ productId: product.id, variantId: variant.id });
      setNotice({ ok: true, text: t('market.notifyMeDone') });
    } catch (e) {
      setNotice({ ok: false, text: e instanceof ApiError ? e.message : t('common.error') });
    } finally {
      setBusy(false);
    }
  }

  const attributes = Object.entries(product.attributes ?? {});

  return (
    <Stack spacing={2.5} data-testid="product-detail">
      <Card variant="outlined">
        <CardContent>
          <Stack direction={{ xs: 'column', md: 'row' }} spacing={3}>
            {product.photos.length > 0 && (
              <Stack spacing={1} sx={{ width: { xs: '100%', md: 280 }, flexShrink: 0 }}>
                <Box
                  component="img"
                  src={apiUrl(product.photos[0]!.url)}
                  alt={product.name}
                  sx={{
                    width: '100%',
                    height: 240,
                    objectFit: 'cover',
                    borderRadius: 2,
                    border: 1,
                    borderColor: colors.surface.border,
                  }}
                />
                {product.photos.length > 1 && (
                  <Stack direction="row" spacing={1} flexWrap="wrap" useFlexGap>
                    {product.photos.slice(1).map((ph) => (
                      <Box
                        key={ph.id}
                        component="img"
                        src={apiUrl(ph.thumbUrl)}
                        alt={product.name}
                        sx={{ width: 56, height: 56, objectFit: 'cover', borderRadius: 1 }}
                      />
                    ))}
                  </Stack>
                )}
              </Stack>
            )}

            <Stack spacing={1.5} sx={{ flex: 1 }}>
              <Box>
                <Typography variant="h4" component="h1" fontWeight={800}>
                  {product.name}
                </Typography>
                <Stack direction="row" spacing={1} alignItems="center" flexWrap="wrap" useFlexGap sx={{ mt: 0.75 }}>
                  <Chip
                    size="small"
                    label={seller.tradeName}
                    component={Link}
                    href={`/lojas/${seller.slug}`}
                    clickable
                    variant="outlined"
                  />
                  {product.brand && (
                    <Typography variant="body2" color="text.secondary">
                      {t('market.brandLabel', { brand: product.brand })}
                    </Typography>
                  )}
                  <Chip
                    size="small"
                    color={variant && !variant.soldOut ? 'success' : 'default'}
                    label={
                      variant && !variant.soldOut
                        ? t('market.stockAvailable', { count: variant.availableStock })
                        : t('search.soldOut')
                    }
                  />
                </Stack>
              </Box>

              {variant && (
                <Stack direction="row" spacing={1.5} alignItems="baseline">
                  {variant.compareAtPriceCents != null && variant.compareAtPriceCents > variant.priceCents && (
                    <Typography variant="body1" color="text.secondary" sx={{ textDecoration: 'line-through' }}>
                      {formatCents(variant.compareAtPriceCents)}
                    </Typography>
                  )}
                  <Typography variant="h4" fontWeight={800} color="primary" data-testid="product-price">
                    {formatCents(variant.priceCents)}
                  </Typography>
                </Stack>
              )}

              {product.description && (
                <Typography variant="body1" color="text.secondary">
                  {product.description}
                </Typography>
              )}

              {product.variants.length > 1 && (
                <Box>
                  <Typography variant="subtitle2" fontWeight={700} sx={{ mb: 0.75 }}>
                    {t('market.chooseVariant')}
                  </Typography>
                  <Stack direction="row" spacing={1} flexWrap="wrap" useFlexGap>
                    {product.variants.map((v) => (
                      <Chip
                        key={v.id}
                        clickable
                        color={variant?.id === v.id ? 'primary' : 'default'}
                        variant={variant?.id === v.id ? 'filled' : 'outlined'}
                        label={`${v.name} · ${formatCents(v.priceCents)}${v.soldOut ? ` (${t('search.soldOut')})` : ''}`}
                        onClick={() => {
                          setSelectedVariantId(v.id);
                          setQuantity(1);
                        }}
                      />
                    ))}
                  </Stack>
                </Box>
              )}

              {variant && !variant.soldOut ? (
                <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1.5} alignItems={{ sm: 'center' }} sx={{ pt: 1 }}>
                  <TextField
                    type="number"
                    size="small"
                    label={t('web.quantity')}
                    value={quantity}
                    onChange={(e) => setQuantity(Math.max(1, Math.min(maxQty, Number(e.target.value) || 1)))}
                    inputProps={{ min: 1, max: maxQty }}
                    sx={{ width: 120 }}
                  />
                  <Button
                    variant="contained"
                    size="large"
                    disabled={busy || !storeOpen}
                    onClick={() => void addToMarketCart()}
                    data-testid="add-product-to-market-cart"
                  >
                    {t('market.addToMarketCart')}
                  </Button>
                </Stack>
              ) : (
                <Button
                  variant="outlined"
                  disabled={busy}
                  onClick={() => void notifyStock()}
                  data-testid="product-notify-me"
                >
                  {t('market.notifyMe')}
                </Button>
              )}

              {!storeOpen && <Alert severity="warning">{t('cart.closed')}</Alert>}

              {notice && (
                <Alert
                  severity={notice.ok ? 'success' : 'error'}
                  action={
                    notice.added ? (
                      <Button component={Link} href="/sacola-lojas" size="small" color="inherit">
                        {t('market.goToMarketCart')}
                      </Button>
                    ) : undefined
                  }
                >
                  {notice.text}
                </Alert>
              )}
            </Stack>
          </Stack>

          {attributes.length > 0 && (
            <>
              <Divider sx={{ my: 2 }} />
              <Stack direction="row" spacing={1} flexWrap="wrap" useFlexGap>
                {attributes.map(([key, value]) => (
                  <Chip key={key} size="small" variant="outlined" label={`${key}: ${value}`} />
                ))}
              </Stack>
            </>
          )}
        </CardContent>
      </Card>

      <Stack direction="row" justifyContent="space-between" alignItems="center" flexWrap="wrap" useFlexGap>
        <Button component={Link} href={`/lojas/${seller.slug}`} variant="outlined">
          {t('web.backToStore')}
        </Button>
        <Typography variant="caption" color="text.secondary" data-testid="product-legal-info">
          {t('web.legalInfo', { legalName: seller.legalName, cnpj: seller.cnpj })}
        </Typography>
      </Stack>
    </Stack>
  );
}
