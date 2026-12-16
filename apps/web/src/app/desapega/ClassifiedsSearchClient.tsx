'use client';

import { useState } from 'react';
import Link from 'next/link';
import Alert from '@mui/material/Alert';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Card from '@mui/material/Card';
import CardActionArea from '@mui/material/CardActionArea';
import CardContent from '@mui/material/CardContent';
import Chip from '@mui/material/Chip';
import MenuItem from '@mui/material/MenuItem';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { ApiError } from '@mawi-market/api-client';
import {
  useCreateSavedSearchAlert,
  useListHomeShowcase,
  useSearchListings,
  type ListingSearchHitDto,
  type PublicListingCardDto,
} from '@mawi-market/api-client/generated';
import { formatCents } from '@mawi-market/domain-ts';
import { t, type MessageKey } from '@mawi-market/i18n';
import { colors } from '@mawi-market/tokens';
import { resolvePublicUrl } from '../../lib/seo';
import { useWebSession } from '../WebSession';

interface CategoryChip {
  id: string;
  name: string;
}

interface Props {
  apiUrl: string;
  categories: CategoryChip[];
  initialCategoryId: string;
  initialItems: PublicListingCardDto[];
}

function parseReaisToCents(raw: string): number | undefined {
  const cleaned = raw.trim().replace(',', '.');
  if (!cleaned) return undefined;
  const parsed = Number(cleaned);
  if (!Number.isFinite(parsed) || parsed < 0) return undefined;
  return Math.round(parsed * 100);
}

export function ClassifiedsSearchClient({ apiUrl, categories, initialCategoryId, initialItems }: Props) {
  const { status } = useWebSession();
  const [queryInput, setQueryInput] = useState('');
  const [appliedQuery, setAppliedQuery] = useState('');
  const [categoryId, setCategoryId] = useState(initialCategoryId);
  const [minPrice, setMinPrice] = useState('');
  const [maxPrice, setMaxPrice] = useState('');
  const [condition, setCondition] = useState('');
  const [sort, setSort] = useState<'relevance' | 'recent' | 'price_asc'>('relevance');

  const [alertOpen, setAlertOpen] = useState(false);
  const [alertName, setAlertName] = useState('');
  const [alertFeedback, setAlertFeedback] = useState<string | null>(null);
  const [alertError, setAlertError] = useState<string | null>(null);

  const createAlertMut = useCreateSavedSearchAlert();

  const minPriceCents = parseReaisToCents(minPrice);
  const maxPriceCents = parseReaisToCents(maxPrice);

  const showcaseQuery = useListHomeShowcase({ limit: 12 });
  const showcaseItems = showcaseQuery.data?.status === 200 ? showcaseQuery.data.data : [];

  const searchQuery = useSearchListings({
    q: appliedQuery || undefined,
    categoryId: categoryId || undefined,
    minPriceCents,
    maxPriceCents,
    condition: condition || undefined,
    sort,
    page: 1,
    pageSize: 30,
  });

  const liveData = searchQuery.data?.status === 200 ? searchQuery.data.data : null;
  const hits: ListingSearchHitDto[] = liveData
    ? liveData.hits
    : initialItems.map((i) => ({
        id: i.id,
        slug: i.slug,
        title: i.title,
        description: '',
        categoryId: i.categoryId,
        categoryName: i.categoryName,
        priceCents: i.priceCents,
        previousPriceCents: i.previousPriceCents,
        condition: i.condition,
        acceptsTrade: i.acceptsTrade,
        city: i.city,
        state: i.state,
        district: i.district,
        attributes: {},
        coverThumbUrl: i.coverThumbUrl,
        publishedAt: i.publishedAt ?? new Date().toISOString(),
        boostRank: i.isHighlighted ? 100 : 0,
        isHighlighted: i.isHighlighted ?? false,
        distanceKm: null,
      }));
  const totalCount = liveData ? liveData.total : hits.length;

  const hasActiveFilter = Boolean(appliedQuery || categoryId || minPrice || maxPrice || condition || sort !== 'relevance');

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    setAppliedQuery(queryInput.trim());
  };

  const handleClear = () => {
    setQueryInput('');
    setAppliedQuery('');
    setCategoryId('');
    setMinPrice('');
    setMaxPrice('');
    setCondition('');
    setSort('relevance');
  };

  const handleSaveAlert = async () => {
    setAlertFeedback(null);
    setAlertError(null);
    const trimmedName = alertName.trim() || appliedQuery || categories.find((c) => c.id === categoryId)?.name || 'Desapega';
    try {
      const res = await createAlertMut.mutateAsync({
        data: {
          name: trimmedName,
          queryText: appliedQuery || null,
          categoryId: categoryId || null,
          city: !appliedQuery && !categoryId ? 'Cidade Exemplo' : null,
          state: null,
          minPriceCents: minPriceCents ?? null,
          maxPriceCents: maxPriceCents ?? null,
          condition: condition || null,
        },
      });
      if (res.status === 201) {
        setAlertFeedback(t('classifiedsSearch.alertSaved'));
        setAlertOpen(false);
        setAlertName('');
      }
    } catch (err) {
      setAlertError(err instanceof ApiError ? err.message : String(err));
    }
  };

  return (
    <Stack spacing={2.5}>
      {showcaseItems.length > 0 && (
        <Box data-testid="classifieds-showcase">
          <Typography variant="h6" fontWeight={800} sx={{ mb: 1.5 }}>
            {t('ads.showcaseTitle')}
          </Typography>
          <Stack direction="row" spacing={1.5} sx={{ overflowX: 'auto', pb: 1 }}>
            {showcaseItems.map((item) => {
              const thumbSrc = resolvePublicUrl(apiUrl, item.coverThumbUrl);
              return (
                <Card
                  key={item.listingId}
                  variant="outlined"
                  data-testid="classifieds-showcase-card"
                  sx={{ minWidth: 230, maxWidth: 250, flexShrink: 0, overflow: 'hidden' }}
                >
                  <CardActionArea component={Link} href={`/desapega/${item.slug}`}>
                    <Box
                      sx={{
                        width: '100%',
                        height: 120,
                        bgcolor: colors.surface.muted,
                        display: 'flex',
                        alignItems: 'center',
                        justifyContent: 'center',
                        overflow: 'hidden',
                      }}
                    >
                      {thumbSrc && (
                        <Box
                          component="img"
                          src={thumbSrc}
                          alt={item.title}
                          sx={{ width: '100%', height: '100%', objectFit: 'cover', display: 'block' }}
                        />
                      )}
                    </Box>
                    <CardContent sx={{ p: 1.5 }}>
                      <Stack spacing={0.5}>
                        <Chip
                          size="small"
                          color="warning"
                          label={t('ads.highlightBadge')}
                          sx={{ alignSelf: 'flex-start' }}
                          data-testid="classifieds-highlight-badge"
                        />
                        <Typography variant="subtitle2" fontWeight={700} noWrap>
                          {item.title}
                        </Typography>
                        <Typography variant="subtitle1" fontWeight={800} color="primary">
                          {item.priceCents != null ? formatCents(item.priceCents) : t('classifieds.priceToAgree')}
                        </Typography>
                        <Typography variant="caption" color="text.secondary" noWrap>
                          {`${item.district} · ${item.city}/${item.state}`}
                        </Typography>
                      </Stack>
                    </CardContent>
                  </CardActionArea>
                </Card>
              );
            })}
          </Stack>
        </Box>
      )}

      <Card variant="outlined">
        <CardContent>
          <Stack component="form" onSubmit={handleSubmit} spacing={2}>
            <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1.5}>
              <TextField
                fullWidth
                size="small"
                placeholder={t('classifiedsSearch.placeholder')}
                value={queryInput}
                onChange={(e) => setQueryInput(e.target.value)}
                slotProps={{ htmlInput: { 'data-testid': 'classifieds-search-input' } }}
              />
              <Button
                type="submit"
                variant="contained"
                data-testid="classifieds-search-submit"
                sx={{ whiteSpace: 'nowrap' }}
              >
                {t('classifiedsSearch.searchBtn')}
              </Button>
            </Stack>

            <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1.5} alignItems={{ sm: 'center' }}>
              <TextField
                size="small"
                type="number"
                label={t('classifiedsSearch.minPrice')}
                value={minPrice}
                onChange={(e) => setMinPrice(e.target.value)}
                slotProps={{ htmlInput: { min: 0, 'data-testid': 'classifieds-min-price' } }}
                sx={{ width: { xs: '100%', sm: 150 } }}
              />
              <TextField
                size="small"
                type="number"
                label={t('classifiedsSearch.maxPrice')}
                value={maxPrice}
                onChange={(e) => setMaxPrice(e.target.value)}
                slotProps={{ htmlInput: { min: 0, 'data-testid': 'classifieds-max-price' } }}
                sx={{ width: { xs: '100%', sm: 150 } }}
              />
              <TextField
                select
                size="small"
                label={t('classifiedsSearch.conditionLabel')}
                value={condition}
                onChange={(e) => setCondition(e.target.value)}
                sx={{ minWidth: 160 }}
              >
                <MenuItem value="">{t('classifiedsSearch.conditionAll')}</MenuItem>
                <MenuItem value="new">{t('classifieds.condition.new')}</MenuItem>
                <MenuItem value="like_new">{t('classifieds.condition.like_new')}</MenuItem>
                <MenuItem value="used">{t('classifieds.condition.used')}</MenuItem>
                <MenuItem value="for_parts">{t('classifieds.condition.for_parts')}</MenuItem>
              </TextField>
              <TextField
                select
                size="small"
                label={t('classifiedsSearch.sortLabel')}
                value={sort}
                onChange={(e) => setSort(e.target.value as 'relevance' | 'recent' | 'price_asc')}
                sx={{ minWidth: 160 }}
              >
                <MenuItem value="relevance">{t('classifiedsSearch.sort.relevance')}</MenuItem>
                <MenuItem value="recent">{t('classifiedsSearch.sort.recent')}</MenuItem>
                <MenuItem value="price_asc">{t('classifiedsSearch.sort.price_asc')}</MenuItem>
              </TextField>
              {hasActiveFilter && (
                <Button size="small" onClick={handleClear}>
                  {t('classifiedsSearch.clearFilters')}
                </Button>
              )}
            </Stack>
          </Stack>
        </CardContent>
      </Card>

      <Stack direction="row" spacing={1} useFlexGap flexWrap="wrap">
        <Chip
          clickable
          onClick={() => setCategoryId('')}
          label={t('classifieds.allCategories')}
          color={!categoryId ? 'primary' : 'default'}
          variant={!categoryId ? 'filled' : 'outlined'}
        />
        {categories.map((cat) => (
          <Chip
            key={cat.id}
            clickable
            onClick={() => setCategoryId(cat.id)}
            label={cat.name}
            color={categoryId === cat.id ? 'primary' : 'default'}
            variant={categoryId === cat.id ? 'filled' : 'outlined'}
          />
        ))}
      </Stack>

      <Stack direction={{ xs: 'column', sm: 'row' }} justifyContent="space-between" alignItems={{ sm: 'center' }} spacing={1}>
        <Typography variant="body2" color="text.secondary" data-testid="classifieds-results-count">
          {t('classifiedsSearch.resultsCount', { count: String(totalCount) })}
        </Typography>

        {status === 'signedIn' ? (
          <Button
            size="small"
            variant="outlined"
            onClick={() => {
              setAlertOpen((o) => !o);
              setAlertName(appliedQuery || '');
              setAlertFeedback(null);
              setAlertError(null);
            }}
            data-testid="save-search-alert-toggle"
          >
            {t('classifiedsSearch.saveAlertBtn')}
          </Button>
        ) : (
          <Button
            component={Link}
            href="/entrar?next=/desapega"
            size="small"
            variant="outlined"
          >
            {t('classifiedsSearch.saveAlertBtn')}
          </Button>
        )}
      </Stack>

      {alertOpen && (
        <Card variant="outlined">
          <CardContent>
            <Stack spacing={1.5}>
              <Typography variant="subtitle2" fontWeight={700}>
                {t('classifiedsSearch.saveAlertTitle')}
              </Typography>
              <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1.5}>
                <TextField
                  fullWidth
                  size="small"
                  label={t('classifiedsSearch.alertNameLabel')}
                  placeholder={t('classifiedsSearch.alertNamePlaceholder')}
                  value={alertName}
                  onChange={(e) => setAlertName(e.target.value)}
                  slotProps={{ htmlInput: { 'data-testid': 'save-search-alert-name' } }}
                />
                <Button
                  variant="contained"
                  disabled={createAlertMut.isPending}
                  onClick={() => void handleSaveAlert()}
                  data-testid="save-search-alert-submit"
                  sx={{ whiteSpace: 'nowrap' }}
                >
                  {t('classifiedsSearch.saveAlertBtn')}
                </Button>
              </Stack>
              {alertError && <Alert severity="error">{alertError}</Alert>}
            </Stack>
          </CardContent>
        </Card>
      )}

      {alertFeedback && (
        <Alert severity="success" data-testid="save-search-alert-success">
          {alertFeedback}
        </Alert>
      )}

      {hits.length === 0 ? (
        <Card variant="outlined">
          <CardContent>
            <Typography color="text.secondary">{t('classifieds.empty')}</Typography>
          </CardContent>
        </Card>
      ) : (
        <Box
          sx={{
            display: 'grid',
            gridTemplateColumns: { xs: '1fr', sm: 'repeat(2, 1fr)', md: 'repeat(3, 1fr)' },
            gap: 2,
          }}
        >
          {hits.map((item) => {
            const thumbSrc = resolvePublicUrl(apiUrl, item.coverThumbUrl);
            const hasDrop =
              item.previousPriceCents != null &&
              item.priceCents != null &&
              item.priceCents < item.previousPriceCents;
            return (
              <Card key={item.id} variant="outlined" data-testid="classifieds-card" sx={{ overflow: 'hidden' }}>
                <CardActionArea component={Link} href={`/desapega/${item.slug}`}>
                  <Box
                    sx={{
                      width: '100%',
                      height: 168,
                      bgcolor: colors.surface.muted,
                      display: 'flex',
                      alignItems: 'center',
                      justifyContent: 'center',
                      overflow: 'hidden',
                    }}
                  >
                    {thumbSrc ? (
                      <Box
                        component="img"
                        src={thumbSrc}
                        alt={item.title}
                        sx={{ width: '100%', height: '100%', objectFit: 'cover', display: 'block' }}
                      />
                    ) : (
                      <Typography variant="caption" color="text.secondary">
                        {item.categoryName}
                      </Typography>
                    )}
                  </Box>
                  <CardContent>
                    <Stack spacing={0.75}>
                      <Typography variant="subtitle1" fontWeight={700} noWrap>
                        {item.title}
                      </Typography>
                      <Stack direction="row" spacing={1} alignItems="baseline">
                        <Typography variant="h6" fontWeight={800} color="primary">
                          {item.priceCents != null ? formatCents(item.priceCents) : t('classifieds.priceToAgree')}
                        </Typography>
                        {hasDrop && item.previousPriceCents != null && (
                          <Typography variant="caption" color="text.secondary" sx={{ textDecoration: 'line-through' }}>
                            {formatCents(item.previousPriceCents)}
                          </Typography>
                        )}
                      </Stack>
                      <Stack direction="row" spacing={0.5} flexWrap="wrap" useFlexGap>
                        {item.isHighlighted && (
                          <Chip
                            size="small"
                            color="warning"
                            label={t('ads.highlightBadge')}
                            data-testid="classifieds-highlight-badge"
                          />
                        )}
                        <Chip size="small" label={t(`classifieds.condition.${item.condition}` as MessageKey)} variant="outlined" />
                        {hasDrop && <Chip size="small" color="success" label={t('classifieds.priceDroppedBadge')} />}
                        {item.acceptsTrade && <Chip size="small" color="secondary" label={t('classifieds.acceptsTrade')} />}
                      </Stack>
                      <Typography variant="caption" color="text.secondary" data-testid="classifieds-card-location">
                        {`${item.district} · ${item.city}/${item.state}`}
                      </Typography>
                    </Stack>
                  </CardContent>
                </CardActionArea>
              </Card>
            );
          })}
        </Box>
      )}
    </Stack>
  );
}
