'use client';

import { Suspense, useEffect, useState, type FormEvent } from 'react';
import Link from 'next/link';
import { useRouter, useSearchParams } from 'next/navigation';
import Alert from '@mui/material/Alert';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Card from '@mui/material/Card';
import CardContent from '@mui/material/CardContent';
import Chip from '@mui/material/Chip';
import Container from '@mui/material/Container';
import MenuItem from '@mui/material/MenuItem';
import Stack from '@mui/material/Stack';
import Tab from '@mui/material/Tab';
import Tabs from '@mui/material/Tabs';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { apiUrl } from '@mawi-market/api-client';
import {
  useSearchProducts,
  useSearchStores,
  useSearchSuggest,
  type ProductSearchResponseDto,
  type SearchSuggestDto,
  type StoreSearchResponseDto,
} from '@mawi-market/api-client/generated';
import { formatCents } from '@mawi-market/domain-ts';
import { t } from '@mawi-market/i18n';

/** Busca de produtos e lojas com facetas e tolerância a erros de digitação (SPEC-SRC-001). */
export default function SearchPage() {
  return (
    <Suspense
      fallback={
        <Container maxWidth="md" sx={{ py: 4 }}>
          <Typography color="text.secondary">{t('common.loading')}</Typography>
        </Container>
      }
    >
      <SearchContent />
    </Suspense>
  );
}

function SearchContent() {
  const router = useRouter();
  const params = useSearchParams();
  const initialQ = params.get('q') ?? '';

  const [input, setInput] = useState(initialQ);
  const [query, setQuery] = useState(initialQ);
  const [tab, setTab] = useState<'products' | 'stores'>('products');
  const [category, setCategory] = useState<string>();
  const [brand, setBrand] = useState<string>();
  const [inStockOnly, setInStockOnly] = useState(false);
  const [deliversToday, setDeliversToday] = useState(false);
  const [sort, setSort] = useState<string>('relevance');

  useEffect(() => {
    const q = params.get('q') ?? '';
    setInput(q);
    setQuery(q);
  }, [params]);

  const productsQuery = useSearchProducts({
    q: query || undefined,
    category,
    brand,
    inStockOnly,
    deliversToday: deliversToday ? true : undefined,
    sort,
    page: 1,
    pageSize: 24,
  });

  const storesQuery = useSearchStores({
    q: query || undefined,
    deliversToday: deliversToday ? true : undefined,
    sort: sort === 'rating' ? 'rating' : 'relevance',
    page: 1,
    pageSize: 24,
  });

  const suggestQuery = useSearchSuggest(
    { q: input.trim(), limit: 6 },
    { query: { enabled: input.trim().length >= 2 && input.trim() !== query.trim(), retry: false } },
  );

  const prodData = productsQuery.data?.status === 200 ? (productsQuery.data.data as ProductSearchResponseDto) : undefined;
  const storeData = storesQuery.data?.status === 200 ? (storesQuery.data.data as StoreSearchResponseDto) : undefined;
  const suggestions = suggestQuery.data?.status === 200 ? (suggestQuery.data.data as SearchSuggestDto).items : [];

  function submit(e: FormEvent) {
    e.preventDefault();
    const cleaned = input.trim();
    setQuery(cleaned);
    router.replace(cleaned ? `/busca?q=${encodeURIComponent(cleaned)}` : '/busca');
  }

  function clearFilters() {
    setCategory(undefined);
    setBrand(undefined);
    setInStockOnly(false);
    setDeliversToday(false);
    setSort('relevance');
  }

  const hasFilters = Boolean(category || brand || inStockOnly || deliversToday || sort !== 'relevance');

  return (
    <Container maxWidth="md" sx={{ py: { xs: 2, md: 4 } }}>
      <Stack spacing={2.5}>
        <Typography variant="h4" component="h1" fontWeight={800}>
          {t('search.title')}
        </Typography>

        <Stack component="form" direction={{ xs: 'column', sm: 'row' }} spacing={1} onSubmit={submit}>
          <TextField
            fullWidth
            size="small"
            placeholder={t('search.placeholder')}
            value={input}
            onChange={(e) => setInput(e.target.value)}
            inputProps={{ 'data-testid': 'search-input' }}
          />
          <Button type="submit" variant="contained" data-testid="search-submit">
            {t('search.submit')}
          </Button>
        </Stack>

        {suggestions.length > 0 && (
          <Stack direction="row" spacing={1} flexWrap="wrap" useFlexGap alignItems="center" data-testid="search-suggestions">
            <Typography variant="caption" color="text.secondary">
              {t('search.suggestionsTitle')}:
            </Typography>
            {suggestions.map((s) => (
              <Chip
                key={`${s.kind}-${s.id}`}
                size="small"
                variant="outlined"
                clickable
                label={s.priceCents != null ? `${s.label} · ${formatCents(s.priceCents)}` : s.label}
                onClick={() => {
                  setInput(s.label);
                  setQuery(s.label);
                  if (s.kind === 'store') setTab('stores');
                }}
              />
            ))}
          </Stack>
        )}

        <Tabs value={tab} onChange={(_, v: 'products' | 'stores') => setTab(v)}>
          <Tab value="products" label={t('search.tabProducts', { count: prodData?.total ?? 0 })} data-testid="search-tab-products" />
          <Tab value="stores" label={t('search.tabStores', { count: storeData?.total ?? 0 })} data-testid="search-tab-stores" />
        </Tabs>

        {tab === 'products' && (
          <Stack spacing={2}>
            <Stack direction="row" spacing={1} flexWrap="wrap" useFlexGap alignItems="center">
              <Chip
                size="small"
                clickable
                color={!category ? 'primary' : 'default'}
                variant={!category ? 'filled' : 'outlined'}
                label={t('search.allCategories')}
                onClick={() => setCategory(undefined)}
              />
              {(prodData?.facets.categories ?? []).map((cat) => (
                <Chip
                  key={cat.value}
                  size="small"
                  clickable
                  color={category === cat.value ? 'primary' : 'default'}
                  variant={category === cat.value ? 'filled' : 'outlined'}
                  label={`${cat.value} (${cat.count})`}
                  onClick={() => setCategory(category === cat.value ? undefined : cat.value)}
                  data-testid="facet-category"
                />
              ))}
              <Chip
                size="small"
                clickable
                color={inStockOnly ? 'success' : 'default'}
                variant={inStockOnly ? 'filled' : 'outlined'}
                label={t('search.inStockOnly')}
                onClick={() => setInStockOnly((v) => !v)}
                data-testid="filter-in-stock"
              />
              <Chip
                size="small"
                clickable
                color={deliversToday ? 'info' : 'default'}
                variant={deliversToday ? 'filled' : 'outlined'}
                label={t('search.deliversToday')}
                onClick={() => setDeliversToday((v) => !v)}
                data-testid="filter-delivers-today"
              />
              <TextField
                select
                size="small"
                label={t('search.sort')}
                value={sort}
                onChange={(e) => setSort(e.target.value)}
                sx={{ minWidth: 180, ml: 'auto' }}
              >
                <MenuItem value="relevance">{t('search.sorts.relevance')}</MenuItem>
                <MenuItem value="price_asc">{t('search.sorts.price_asc')}</MenuItem>
                <MenuItem value="price_desc">{t('search.sorts.price_desc')}</MenuItem>
                <MenuItem value="rating">{t('search.sorts.rating')}</MenuItem>
              </TextField>
              {hasFilters && (
                <Button size="small" onClick={clearFilters}>
                  {t('search.clearFilters')}
                </Button>
              )}
            </Stack>

            {productsQuery.isError && <Alert severity="error">{t('common.error')}</Alert>}

            {!productsQuery.isLoading && (prodData?.hits.length ?? 0) === 0 && (
              <Alert severity="info">{t('search.empty')}</Alert>
            )}

            <Stack spacing={1.5}>
              {(prodData?.hits ?? []).map((hit) => (
                <Card key={hit.id} variant="outlined" data-testid="search-product-card">
                  <CardContent>
                    <Stack direction={{ xs: 'column', sm: 'row' }} spacing={2} alignItems={{ sm: 'center' }} justifyContent="space-between">
                      <Stack direction="row" spacing={1.5} alignItems="center" sx={{ flex: 1 }}>
                        {hit.thumbUrl && (
                          <Box
                            component="img"
                            src={apiUrl(hit.thumbUrl)}
                            alt={hit.name}
                            sx={{ width: 64, height: 64, borderRadius: 1.5, objectFit: 'cover', flexShrink: 0 }}
                          />
                        )}
                        <Stack spacing={0.5}>
                          <Typography variant="subtitle1" fontWeight={700}>
                            {hit.name}
                          </Typography>
                          <Typography variant="body2" color="text.secondary">
                            {`${hit.sellerName} · ${hit.categoryName}${hit.brand ? ` · ${hit.brand}` : ''}`}
                          </Typography>
                          <Stack direction="row" spacing={1} flexWrap="wrap" useFlexGap>
                            <Chip
                              size="small"
                              color={hit.inStock ? 'success' : 'default'}
                              variant="outlined"
                              label={hit.inStock ? t('search.inStock') : t('search.soldOut')}
                            />
                            {hit.deliversToday && (
                              <Chip size="small" color="info" variant="outlined" label={t('search.deliversTodayBadge')} />
                            )}
                          </Stack>
                        </Stack>
                      </Stack>
                      <Stack alignItems={{ xs: 'flex-start', sm: 'flex-end' }} spacing={0.5}>
                        {hit.hasPromo && (
                          <Typography variant="caption" color="text.secondary" sx={{ textDecoration: 'line-through' }}>
                            {formatCents(hit.originalPriceCents)}
                          </Typography>
                        )}
                        <Typography variant="h6" fontWeight={800} color="primary">
                          {formatCents(hit.priceCents)}
                        </Typography>
                        <Button component={Link} href={`/lojas/${hit.sellerSlug}`} size="small" variant="outlined">
                          {t('search.visitStore')}
                        </Button>
                      </Stack>
                    </Stack>
                  </CardContent>
                </Card>
              ))}
            </Stack>
          </Stack>
        )}

        {tab === 'stores' && (
          <Stack spacing={1.5}>
            {storesQuery.isError && <Alert severity="error">{t('common.error')}</Alert>}
            {!storesQuery.isLoading && (storeData?.hits.length ?? 0) === 0 && (
              <Alert severity="info">{t('search.empty')}</Alert>
            )}
            {(storeData?.hits ?? []).map((store) => (
              <Card key={store.id} variant="outlined" data-testid="search-store-card">
                <CardContent>
                  <Stack direction="row" justifyContent="space-between" alignItems="center" spacing={2}>
                    <Stack direction="row" spacing={1.5} alignItems="center">
                      {store.logoThumbUrl && (
                        <Box
                          component="img"
                          src={apiUrl(store.logoThumbUrl)}
                          alt={store.tradeName}
                          sx={{ width: 48, height: 48, borderRadius: 1.5, objectFit: 'cover', flexShrink: 0 }}
                        />
                      )}
                      <Stack spacing={0.25}>
                        <Typography variant="subtitle1" fontWeight={700}>
                          {store.tradeName}
                        </Typography>
                        <Typography variant="body2" color="text.secondary">
                          {`${store.district ? `${store.district} · ` : ''}${store.city}/${store.state}`}
                        </Typography>
                      </Stack>
                    </Stack>
                    <Button component={Link} href={`/lojas/${store.slug}`} size="small" variant="contained">
                      {t('search.visitStore')}
                    </Button>
                  </Stack>
                </CardContent>
              </Card>
            ))}
          </Stack>
        )}
      </Stack>
    </Container>
  );
}
