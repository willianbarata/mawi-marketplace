'use client';

import { useState } from 'react';
import Link from 'next/link';
import { useRouter } from 'next/navigation';
import Alert from '@mui/material/Alert';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Card from '@mui/material/Card';
import CardContent from '@mui/material/CardContent';
import Checkbox from '@mui/material/Checkbox';
import Chip from '@mui/material/Chip';
import Divider from '@mui/material/Divider';
import FormControlLabel from '@mui/material/FormControlLabel';
import MenuItem from '@mui/material/MenuItem';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { useQueryClient } from '@tanstack/react-query';
import { ApiError, apiUrl } from '@mawi-market/api-client';
import { getGetCartQueryKey, putCartLine, useGetCart, type CartDto } from '@mawi-market/api-client/generated';
import { formatCents } from '@mawi-market/domain-ts';
import { t, type MessageKey } from '@mawi-market/i18n';
import { colors } from '@mawi-market/tokens';
import { PriceTag } from '@mawi-market/ui';
import type { PublicMenuData, PublicMenuItem, PublicProductsData, PublicReviewsData, PublicSellerDetail } from '../../../lib/server-api';
import { useWebSession } from '../../WebSession';

const brl = new Intl.NumberFormat('pt-BR', { style: 'currency', currency: 'BRL' });

/** Cardápio interativo + avaliações + identificação legal na página SSR da loja (SPEC-WEB-001). */
export function StoreMenuClient({
  seller,
  initialMenu,
  initialProducts,
  initialReviews,
}: {
  seller: PublicSellerDetail;
  initialMenu: PublicMenuData;
  initialProducts?: PublicProductsData | null;
  initialReviews: PublicReviewsData | null;
}) {
  const router = useRouter();
  const queryClient = useQueryClient();
  const { status } = useWebSession();
  const cart = useGetCart({ query: { enabled: status === 'signedIn', retry: false } });
  const cartData = cart.data?.status === 200 ? (cart.data.data as CartDto) : undefined;

  const [expandedId, setExpandedId] = useState<string | null>(null);
  const [conflictPayload, setConflictPayload] = useState<{
    itemId: string;
    sizeId: string | null;
    secondFlavorId: string | null;
    optionIds: string[];
    quantity: number;
  } | null>(null);
  const [notice, setNotice] = useState<{ ok: boolean; text: string }>();

  const halfCandidates = initialMenu.sections.flatMap((s) => s.items).filter((i) => i.allowsHalfAndHalf && i.available && !i.soldOut);

  async function addToCart(payload: {
    itemId: string;
    sizeId: string | null;
    secondFlavorId: string | null;
    optionIds: string[];
    quantity: number;
    replaceCart?: boolean;
  }) {
    if (status !== 'signedIn') {
      router.push(`/entrar?next=${encodeURIComponent(`/lojas/${seller.slug}`)}`);
      return;
    }

    setNotice(undefined);
    setConflictPayload(null);
    try {
      await putCartLine({
        lineId: null,
        itemId: payload.itemId,
        sizeId: payload.sizeId,
        secondFlavorId: payload.secondFlavorId,
        optionIds: payload.optionIds,
        quantity: payload.quantity,
        notes: null,
        replaceCart: payload.replaceCart ?? false,
      });
      await queryClient.invalidateQueries({ queryKey: getGetCartQueryKey() });
      setExpandedId(null);
      setNotice({ ok: true, text: t('web.addedToCart') });
    } catch (e) {
      if (e instanceof ApiError && e.code === 'ordering.cart_other_store') {
        setConflictPayload(payload);
        setNotice({ ok: false, text: e.message });
      } else {
        setNotice({ ok: false, text: e instanceof ApiError ? e.message : t('common.error') });
      }
    }
  }

  const coverSrc = seller.coverThumbUrl ?? seller.coverUrl;
  const logoSrc = seller.logoThumbUrl ?? seller.logoUrl;
  const initials = seller.tradeName
    .trim()
    .split(/\s+/)
    .slice(0, 2)
    .map((p) => p[0]?.toUpperCase() ?? '')
    .join('');

  return (
    <Stack spacing={2.5}>
      <Box
        sx={{
          borderRadius: 2,
          overflow: 'hidden',
          border: 1,
          borderColor: colors.surface.border,
          bgcolor: colors.surface.paper,
        }}
      >
        {coverSrc ? (
          <Box
            component="img"
            src={apiUrl(coverSrc)}
            alt={t('store.branding.coverAlt', { name: seller.tradeName })}
            data-testid="store-cover"
            sx={{ width: '100%', height: { xs: 140, sm: 200 }, objectFit: 'cover', display: 'block', bgcolor: colors.surface.muted }}
          />
        ) : (
          <Box sx={{ width: '100%', height: 64, bgcolor: colors.surface.muted }} />
        )}
        <Stack spacing={1} sx={{ p: 2 }}>
          <Stack direction="row" spacing={1.5} alignItems="center">
            {logoSrc ? (
              <Box
                component="img"
                src={apiUrl(logoSrc)}
                alt={t('store.branding.logoAlt', { name: seller.tradeName })}
                data-testid="store-logo"
                sx={{
                  width: 64,
                  height: 64,
                  borderRadius: 2,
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
                  width: 64,
                  height: 64,
                  borderRadius: 2,
                  flexShrink: 0,
                  display: 'flex',
                  alignItems: 'center',
                  justifyContent: 'center',
                  bgcolor: colors.surface.muted,
                  color: colors.brand.main,
                  fontWeight: 800,
                  fontSize: 22,
                }}
              >
                {initials}
              </Box>
            )}
            <Typography variant="h4" component="h1" fontWeight={800}>
              {seller.tradeName}
            </Typography>
          </Stack>
          <Stack direction="row" spacing={1} alignItems="center" flexWrap="wrap" useFlexGap>
          <Chip
            label={t(`storeStatus.${initialMenu.status.state}` as MessageKey)}
            color={initialMenu.status.state === 'open' ? 'success' : 'default'}
            data-testid="store-status"
          />
          {initialReviews && (
            <Chip
              variant="outlined"
              data-testid="store-rating"
              label={
                initialReviews.summary.isNew || initialReviews.summary.average == null
                  ? t('reviews.newStore')
                  : t('reviews.ratingSummary', {
                      average: initialReviews.summary.average.toFixed(1).replace('.', ','),
                      count: initialReviews.summary.reviewCount,
                    })
              }
            />
          )}
          {(seller.district || seller.city) && (
            <Typography variant="body2" color="text.secondary">
              {[seller.district, seller.city && seller.state ? `${seller.city}/${seller.state}` : seller.city, seller.publicPhone]
                .filter(Boolean)
                .join(' · ')}
            </Typography>
          )}
        </Stack>
        {initialMenu.status.state !== 'open' && <Alert severity="warning">{t('cart.closed')}</Alert>}
        </Stack>
      </Box>

      {notice && (
        <Alert
          severity={notice.ok ? 'success' : 'warning'}
          action={
            conflictPayload ? (
              <Button
                size="small"
                color="inherit"
                data-testid="replace-cart"
                onClick={() => void addToCart({ ...conflictPayload, replaceCart: true })}
              >
                {t('cart.replace')}
              </Button>
            ) : notice.ok ? (
              <Button component={Link} href="/sacola" size="small" color="inherit">
                {t('web.goToCart')}
              </Button>
            ) : undefined
          }
        >
          {notice.text}
        </Alert>
      )}

      {initialMenu.sections.length === 0 && (initialProducts?.products.length ?? 0) === 0 && (
        <Typography color="text.secondary">{t('catalog.public.empty')}</Typography>
      )}

      {initialProducts && initialProducts.products.length > 0 && (
        <Card variant="outlined" component="section" aria-label={t('market.storeProductsTitle')} data-testid="store-retail-products">
          <CardContent>
            <Typography variant="h6" component="h2" fontWeight={700} sx={{ mb: 1.5 }}>
              {t('market.storeProductsTitle')}
            </Typography>
            <Stack divider={<Divider flexItem />} spacing={1.5}>
              {initialProducts.products.map((prod) => (
                <Stack
                  key={prod.id}
                  direction={{ xs: 'column', sm: 'row' }}
                  justifyContent="space-between"
                  alignItems={{ sm: 'center' }}
                  spacing={1.5}
                  data-testid="store-retail-product-card"
                >
                  <Stack direction="row" spacing={1.5} alignItems="center" sx={{ flex: 1 }}>
                    {prod.photos[0] && (
                      <Box
                        component="img"
                        src={apiUrl(prod.photos[0].thumbUrl)}
                        alt={prod.name}
                        sx={{ width: 64, height: 64, borderRadius: 1.5, objectFit: 'cover', flexShrink: 0 }}
                      />
                    )}
                    <Stack spacing={0.25}>
                      <Typography fontWeight={700}>{prod.name}</Typography>
                      {prod.description && (
                        <Typography variant="body2" color="text.secondary">
                          {prod.description}
                        </Typography>
                      )}
                      <Stack direction="row" spacing={1} alignItems="center">
                        <Typography fontWeight={800} color="primary">
                          {formatCents(prod.minPriceCents)}
                        </Typography>
                        <Chip
                          size="small"
                          color={!prod.soldOut ? 'success' : 'default'}
                          variant="outlined"
                          label={!prod.soldOut ? t('search.inStock') : t('search.soldOut')}
                        />
                      </Stack>
                    </Stack>
                  </Stack>
                  <Button
                    component={Link}
                    href={`/lojas/${seller.slug}/produtos/${prod.slug}`}
                    variant="outlined"
                    size="small"
                    data-testid="view-retail-product"
                  >
                    {t('market.viewProduct')}
                  </Button>
                </Stack>
              ))}
            </Stack>
          </CardContent>
        </Card>
      )}

      {initialMenu.sections.map((section) => (
        <Card key={section.id} variant="outlined" component="section" aria-label={section.name}>
          <CardContent>
            <Typography variant="h6" component="h2" fontWeight={700} sx={{ mb: 1.5 }}>
              {section.name}
            </Typography>
            <Stack divider={<Divider flexItem />} spacing={2}>
              {section.items.map((item) => (
                <MenuItemCard
                  key={item.id}
                  item={item}
                  storeOpen={initialMenu.status.state === 'open'}
                  expanded={expandedId === item.id}
                  onToggle={() => {
                    if (status !== 'signedIn') {
                      router.push(`/entrar?next=${encodeURIComponent(`/lojas/${seller.slug}`)}`);
                      return;
                    }
                    setExpandedId((cur) => (cur === item.id ? null : item.id));
                  }}
                  halfCandidates={halfCandidates.filter((c) => c.id !== item.id)}
                  onConfirm={(p) => void addToCart(p)}
                />
              ))}
            </Stack>
          </CardContent>
        </Card>
      ))}

      {cartData && cartData.itemCount > 0 && (
        <Card variant="outlined" sx={{ position: 'sticky', bottom: 12, bgcolor: 'background.paper', zIndex: 5 }}>
          <CardContent sx={{ py: 1.5, '&:last-child': { pb: 1.5 } }}>
            <Stack direction="row" justifyContent="space-between" alignItems="center" spacing={2}>
              <Typography fontWeight={700}>
                {t('web.nav.cartCount', { count: cartData.itemCount })} · {formatCents(cartData.subtotalCents)}
              </Typography>
              <Button component={Link} href="/sacola" variant="contained" data-testid="go-to-cart">
                {t('web.goToCart')}
              </Button>
            </Stack>
          </CardContent>
        </Card>
      )}

      {initialReviews && initialReviews.items.length > 0 && (
        <Card variant="outlined" component="section" aria-label={t('reviews.title')} data-testid="store-reviews">
          <CardContent>
            <Typography variant="h6" component="h2" fontWeight={700} sx={{ mb: 1 }}>
              {t('reviews.title')} ({initialReviews.summary.reviewCount})
            </Typography>
            <Stack divider={<Divider flexItem />} spacing={1.5}>
              {initialReviews.items.map((rev) => (
                <Stack key={rev.id} spacing={0.5}>
                  <Typography fontWeight={600}>
                    {rev.authorFirstName ?? t('reviews.anonymous')} · {'★'.repeat(rev.rating)}
                  </Typography>
                  {rev.tags.length > 0 && (
                    <Typography variant="caption" color="text.secondary">
                      {rev.tags.map((tag) => t(`reviews.tags.${tag}` as MessageKey)).join(' · ')}
                    </Typography>
                  )}
                  {rev.comment && <Typography variant="body2">{rev.comment}</Typography>}
                  {rev.answerText && (
                    <Typography variant="body2" color="text.secondary">
                      <b>{t('reviews.storeReply')}:</b> {rev.answerText}
                    </Typography>
                  )}
                </Stack>
              ))}
            </Stack>
          </CardContent>
        </Card>
      )}

      {/* Decreto 7.962/2013 (RN-WEB-03): identificação legal clara da empresa na página da loja. */}
      <Box component="footer" sx={{ pt: 1, pb: 3 }} data-testid="store-legal-info">
        <Typography variant="caption" color="text.secondary">
          {t('web.legalInfo', { legalName: seller.legalName, cnpj: seller.cnpj })}
        </Typography>
      </Box>
    </Stack>
  );
}

function MenuItemCard({
  item,
  storeOpen,
  expanded,
  onToggle,
  halfCandidates,
  onConfirm,
}: {
  item: PublicMenuItem;
  storeOpen: boolean;
  expanded: boolean;
  onToggle: () => void;
  halfCandidates: PublicMenuItem[];
  onConfirm: (payload: { itemId: string; sizeId: string | null; secondFlavorId: string | null; optionIds: string[]; quantity: number }) => void;
}) {
  const [sizeId, setSizeId] = useState<string>(item.sizes[0]?.id ?? '');
  const [secondFlavorId, setSecondFlavorId] = useState<string>('');
  const [optionIds, setOptionIds] = useState<string[]>([]);
  const [quantity, setQuantity] = useState(1);

  const canBuy = storeOpen && item.available && !item.soldOut;

  function toggleOption(groupId: string, optionId: string, max: number) {
    const group = item.optionGroups.find((g) => g.id === groupId);
    if (!group) return;
    const inGroup = new Set(group.options.map((o) => o.id));
    setOptionIds((cur) => {
      if (cur.includes(optionId)) return cur.filter((x) => x !== optionId);
      const selectedInGroup = cur.filter((x) => inGroup.has(x));
      if (max === 1) {
        return [...cur.filter((x) => !inGroup.has(x)), optionId];
      }
      if (selectedInGroup.length >= max) return cur;
      return [...cur, optionId];
    });
  }

  return (
    <Stack spacing={1} sx={{ opacity: item.available ? 1 : 0.55 }} data-testid="public-menu-item">
      <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1.5} alignItems={{ sm: 'flex-start' }}>
        {item.photos[0] && (
          <Box
            component="img"
            src={apiUrl(item.photos[0].thumbUrl)}
            alt={item.name}
            loading="lazy"
            sx={{ width: { xs: '100%', sm: 132 }, height: { xs: 180, sm: 99 }, objectFit: 'cover', borderRadius: 2, flexShrink: 0 }}
          />
        )}
        <Stack spacing={0.5} sx={{ flex: 1 }}>
          <Stack direction="row" spacing={1} alignItems="center" flexWrap="wrap" useFlexGap>
            <Typography fontWeight={700} sx={{ flex: 1 }}>
              {item.name}
            </Typography>
            {item.soldOut ? (
              <Chip size="small" color="warning" label={t('catalog.public.soldOut')} />
            ) : !item.available ? (
              <Chip size="small" label={t('catalog.public.unavailable')} />
            ) : null}
            {item.sizes.length > 0 ? (
              <Typography fontWeight={700}>{t('catalog.fromPrice', { price: brl.format(item.priceCents / 100) })}</Typography>
            ) : (
              <PriceTag cents={item.priceCents} />
            )}
          </Stack>
          {item.description && (
            <Typography variant="body2" color="text.secondary">
              {item.description}
            </Typography>
          )}
          {item.sizes.length > 0 && (
            <Typography variant="caption" color="text.secondary">
              {item.sizes.map((s) => `${s.name} ${brl.format(s.priceCents / 100)}`).join(' · ')}
            </Typography>
          )}
          {item.allowsHalfAndHalf && (
            <Typography variant="caption" color="text.secondary">
              {t('catalog.public.halfAndHalf')}
            </Typography>
          )}
          {item.availableFrom && item.availableTo && (
            <Typography variant="caption" color="text.secondary">
              {t('catalog.public.hours', { from: item.availableFrom, to: item.availableTo })}
            </Typography>
          )}
          {canBuy && (
            <Box sx={{ pt: 0.5 }}>
              <Button size="small" variant={expanded ? 'outlined' : 'contained'} onClick={onToggle} data-testid={`add-item-${item.id}`}>
                {t('web.addItem')}
              </Button>
            </Box>
          )}
        </Stack>
      </Stack>

      {expanded && canBuy && (
        <Card variant="outlined" sx={{ bgcolor: 'action.hover' }}>
          <CardContent sx={{ py: 1.5, '&:last-child': { pb: 1.5 } }}>
            <Stack spacing={1.25}>
              {item.sizes.length > 0 && (
                <TextField
                  select
                  size="small"
                  label={t('web.chooseSize')}
                  value={sizeId}
                  onChange={(e) => setSizeId(e.target.value)}
                >
                  {item.sizes.map((s) => (
                    <MenuItem key={s.id} value={s.id}>
                      {s.name} — {brl.format(s.priceCents / 100)}
                    </MenuItem>
                  ))}
                </TextField>
              )}

              {item.allowsHalfAndHalf && halfCandidates.length > 0 && (
                <TextField
                  select
                  size="small"
                  label={t('web.chooseSecondFlavor')}
                  value={secondFlavorId}
                  onChange={(e) => setSecondFlavorId(e.target.value)}
                >
                  <MenuItem value="">{t('web.noSecondFlavor')}</MenuItem>
                  {halfCandidates.map((c) => (
                    <MenuItem key={c.id} value={c.id}>
                      {c.name}
                    </MenuItem>
                  ))}
                </TextField>
              )}

              {item.optionGroups.map((group) => (
                <Stack key={group.id} spacing={0.25}>
                  <Typography variant="body2" fontWeight={600}>
                    {group.name} ({t('catalog.groupRange', { min: group.min, max: group.max })})
                  </Typography>
                  {group.options.map((opt) => (
                    <FormControlLabel
                      key={opt.id}
                      control={
                        <Checkbox
                          size="small"
                          checked={optionIds.includes(opt.id)}
                          onChange={() => toggleOption(group.id, opt.id, group.max)}
                        />
                      }
                      label={opt.priceCents ? `${opt.name} (+${brl.format(opt.priceCents / 100)})` : opt.name}
                    />
                  ))}
                </Stack>
              ))}

              <Stack direction="row" spacing={1} alignItems="center">
                <Button size="small" variant="outlined" onClick={() => setQuantity((q) => Math.max(1, q - 1))}>
                  −
                </Button>
                <Typography fontWeight={700}>{quantity}</Typography>
                <Button size="small" variant="outlined" onClick={() => setQuantity((q) => q + 1)}>
                  +
                </Button>
                <Button
                  variant="contained"
                  size="small"
                  data-testid="confirm-add"
                  onClick={() =>
                    onConfirm({
                      itemId: item.id,
                      sizeId: item.sizes.length > 0 ? sizeId || item.sizes[0]!.id : null,
                      secondFlavorId: secondFlavorId || null,
                      optionIds,
                      quantity,
                    })
                  }
                >
                  {t('cart.add')}
                </Button>
              </Stack>
            </Stack>
          </CardContent>
        </Card>
      )}
    </Stack>
  );
}
