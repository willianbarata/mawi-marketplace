'use client';

import { Suspense, useEffect, useMemo, useState } from 'react';
import Link from 'next/link';
import { useSearchParams } from 'next/navigation';
import Alert from '@mui/material/Alert';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Card from '@mui/material/Card';
import CardContent from '@mui/material/CardContent';
import Chip from '@mui/material/Chip';
import Container from '@mui/material/Container';
import FormControlLabel from '@mui/material/FormControlLabel';
import MenuItem from '@mui/material/MenuItem';
import Stack from '@mui/material/Stack';
import Switch from '@mui/material/Switch';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { useQueryClient } from '@tanstack/react-query';
import { ApiError } from '@mawi-market/api-client';
import {
  getListMyListingsQueryKey,
  useCreateListing,
  useDeleteListingPhoto,
  useGetCategoryTree,
  useGetMyListing,
  usePublishListing,
  useReorderListingPhotos,
  useUpdateListing,
  useUploadListingPhoto,
  type AttributeDto,
  type CategoryNodeDto,
  type MyListingDto,
} from '@mawi-market/api-client/generated';
import { t, type MessageKey } from '@mawi-market/i18n';
import { colors } from '@mawi-market/tokens';
import { resolvePublicUrl } from '../../../lib/seo';
import { useWebSession } from '../../WebSession';

interface FlatCategory {
  id: string;
  label: string;
  attributes: AttributeDto[];
}

function flattenCategories(nodes: CategoryNodeDto[]): FlatCategory[] {
  const out: FlatCategory[] = [];
  const walk = (list: CategoryNodeDto[], parentAttrs: AttributeDto[], prefix: string) => {
    for (const node of list) {
      if (node.name.toLowerCase().includes('proibidos')) continue;
      const mergedAttrs = [...parentAttrs, ...(node.attributes ?? [])];
      const label = prefix ? `${prefix} › ${node.name}` : node.name;
      out.push({ id: node.id, label, attributes: mergedAttrs });
      const children = Array.isArray(node.children) ? (node.children as CategoryNodeDto[]) : [];
      if (children.length > 0) {
        walk(children, mergedAttrs, label);
      }
    }
  };
  walk(nodes, [], '');
  return out;
}

function parseReaisToCents(raw: string): number | null {
  const trimmed = raw.trim().replace(/\./g, '').replace(',', '.');
  if (!trimmed) return null;
  const num = Number(trimmed);
  if (!Number.isFinite(num) || num < 0) return null;
  return Math.round(num * 100);
}

function formatCentsInput(cents: number | null | undefined): string {
  if (cents == null) return '';
  return (cents / 100).toFixed(2).replace('.', ',');
}

function errorMessage(err: unknown): string {
  if (err instanceof ApiError) {
    return err.message;
  }
  return err instanceof Error ? err.message : String(err);
}

const CONDITIONS = ['new', 'like_new', 'used', 'for_parts', 'not_applicable'] as const;

function NewListingInner() {
  const searchParams = useSearchParams();
  const editId = searchParams.get('id');
  const { status, apiUrl } = useWebSession();
  const queryClient = useQueryClient();

  const catTree = useGetCategoryTree({ vertical: 'classifieds' });
  const flatCategories = useMemo(() => {
    const raw = catTree.data?.status === 200 ? (catTree.data.data as CategoryNodeDto[]) : [];
    return flattenCategories(raw);
  }, [catTree.data]);

  const existingQuery = useGetMyListing(editId ?? '', {
    query: { enabled: status === 'signedIn' && Boolean(editId) },
  });

  const [listing, setListing] = useState<MyListingDto | null>(null);
  const [categoryId, setCategoryId] = useState('');
  const [title, setTitle] = useState('');
  const [description, setDescription] = useState('');
  const [priceReais, setPriceReais] = useState('');
  const [condition, setCondition] = useState<string>('like_new');
  const [acceptsTrade, setAcceptsTrade] = useState(false);
  const [city, setCity] = useState('Cidade Exemplo');
  const [stateUf, setStateUf] = useState('SP');
  const [district, setDistrict] = useState('Jardim América');
  const [attributes, setAttributes] = useState<Record<string, string>>({});
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);

  useEffect(() => {
    const first = flatCategories[0];
    if (!categoryId && first && !editId) {
      setCategoryId(first.id);
    }
  }, [categoryId, flatCategories, editId]);

  useEffect(() => {
    if (existingQuery.data?.status === 200) {
      const dto = existingQuery.data.data as MyListingDto;
      setListing(dto);
      setCategoryId(dto.categoryId);
      setTitle(dto.title);
      setDescription(dto.description);
      setPriceReais(formatCentsInput(dto.priceCents));
      setCondition(dto.condition);
      setAcceptsTrade(dto.acceptsTrade);
      setCity(dto.city);
      setStateUf(dto.state);
      setDistrict(dto.district);
      setAttributes(dto.attributes ?? {});
    }
  }, [existingQuery.data]);

  const selectedCategory = useMemo(
    () => flatCategories.find((c) => c.id === categoryId) ?? null,
    [flatCategories, categoryId],
  );

  const createMutation = useCreateListing();
  const updateMutation = useUpdateListing();
  const uploadPhotoMutation = useUploadListingPhoto();
  const deletePhotoMutation = useDeleteListingPhoto();
  const reorderPhotosMutation = useReorderListingPhotos();
  const publishMutation = usePublishListing();

  if (status === 'loading') {
    return null;
  }

  if (status !== 'signedIn') {
    return (
      <Container maxWidth="sm" sx={{ py: 5 }}>
        <Card variant="outlined">
          <CardContent>
            <Stack spacing={2}>
              <Typography variant="h5" fontWeight={800}>
                {t('classifieds.form.createTitle')}
              </Typography>
              <Typography color="text.secondary">{t('classifieds.form.loginRequired')}</Typography>
              <Button component={Link} href="/entrar?next=/desapega/novo" variant="contained">
                {t('web.nav.signIn')}
              </Button>
            </Stack>
          </CardContent>
        </Card>
      </Container>
    );
  }

  const handleSave = async (e: React.FormEvent) => {
    e.preventDefault();
    setError(null);
    setNotice(null);
    const cleanedAttributes: Record<string, string> = {};
    for (const [k, v] of Object.entries(attributes)) {
      if (v.trim()) cleanedAttributes[k] = v.trim();
    }

    const payload = {
      categoryId,
      title,
      description,
      priceCents: parseReaisToCents(priceReais),
      condition,
      acceptsTrade,
      attributes: cleanedAttributes,
      city,
      state: stateUf.trim().toUpperCase(),
      district,
    };

    try {
      if (listing) {
        const res = await updateMutation.mutateAsync({ id: listing.id, data: payload });
        if (res.status === 200) {
          setListing(res.data);
          setNotice(t('classifieds.form.updatedSaved'));
          void queryClient.invalidateQueries({ queryKey: getListMyListingsQueryKey() });
        }
      } else {
        const res = await createMutation.mutateAsync({ data: payload });
        if (res.status === 201) {
          setListing(res.data);
          setNotice(t('classifieds.form.draftSaved'));
          void queryClient.invalidateQueries({ queryKey: getListMyListingsQueryKey() });
        }
      }
    } catch (err) {
      setError(errorMessage(err));
    }
  };

  const handlePhotoUpload = async (file: File | undefined) => {
    if (!file || !listing) return;
    setError(null);
    try {
      const res = await uploadPhotoMutation.mutateAsync({ id: listing.id, data: { file } });
      if (res.status === 200) {
        setListing(res.data);
        void queryClient.invalidateQueries({ queryKey: getListMyListingsQueryKey() });
      }
    } catch (err) {
      setError(errorMessage(err));
    }
  };

  const handleRemovePhoto = async (photoId: string) => {
    if (!listing) return;
    setError(null);
    try {
      const res = await deletePhotoMutation.mutateAsync({ id: listing.id, photoId });
      if (res.status === 200) {
        setListing(res.data);
      }
    } catch (err) {
      setError(errorMessage(err));
    }
  };

  const handleMakeCover = async (photoId: string) => {
    if (!listing) return;
    setError(null);
    const ordered = [photoId, ...listing.photos.map((p) => p.id).filter((id) => id !== photoId)];
    try {
      const res = await reorderPhotosMutation.mutateAsync({ id: listing.id, data: { photoIds: ordered } });
      if (res.status === 200) {
        setListing(res.data);
      }
    } catch (err) {
      setError(errorMessage(err));
    }
  };

  const handlePublish = async () => {
    if (!listing) return;
    setError(null);
    setNotice(null);
    try {
      const res = await publishMutation.mutateAsync({ id: listing.id });
      if (res.status === 200) {
        setListing(res.data);
        if (res.data.status === 'rejected') {
          setError(res.data.rejectionReason ?? t('classifieds.status.rejected'));
        } else {
          setNotice(
            res.data.status === 'published'
              ? t('classifieds.form.publishedSuccess')
              : t('classifieds.form.underReviewNotice'),
          );
        }
        void queryClient.invalidateQueries({ queryKey: getListMyListingsQueryKey() });
      }
    } catch (err) {
      setError(errorMessage(err));
    }
  };

  return (
    <Container maxWidth="md" sx={{ py: { xs: 3, md: 5 } }}>
      <Stack spacing={3}>
        <Stack direction="row" justifyContent="space-between" alignItems="center">
          <Typography variant="h4" component="h1" fontWeight={800}>
            {listing ? t('classifieds.form.editTitle') : t('classifieds.form.createTitle')}
          </Typography>
          <Button component={Link} href="/meus-anuncios" size="small">
            {t('classifieds.form.goToMyListings')}
          </Button>
        </Stack>

        {error && (
          <Alert severity="error" data-testid="listing-form-error">
            {error}
          </Alert>
        )}
        {notice && (
          <Alert
            severity="success"
            data-testid="listing-form-notice"
            action={
              listing?.status === 'published' ? (
                <Button component={Link} href={`/desapega/${listing.slug}`} size="small" color="inherit" data-testid="listing-view-public-link">
                  {t('classifieds.form.viewPublic')}
                </Button>
              ) : undefined
            }
          >
            {notice}
          </Alert>
        )}

        <Card variant="outlined">
          <CardContent>
            <Box component="form" onSubmit={handleSave}>
              <Stack spacing={2}>
                <TextField
                  select
                  required
                  label={t('classifieds.form.category')}
                  value={categoryId}
                  onChange={(e) => setCategoryId(e.target.value)}
                  inputProps={{ 'data-testid': 'listing-category' }}
                >
                  {flatCategories.map((c) => (
                    <MenuItem key={c.id} value={c.id}>
                      {c.label}
                    </MenuItem>
                  ))}
                </TextField>

                <TextField
                  required
                  label={t('classifieds.form.title')}
                  value={title}
                  onChange={(e) => setTitle(e.target.value)}
                  inputProps={{ maxLength: 100, 'data-testid': 'listing-title' }}
                />

                <TextField
                  required
                  multiline
                  minRows={3}
                  label={t('classifieds.form.description')}
                  value={description}
                  onChange={(e) => setDescription(e.target.value)}
                  inputProps={{ maxLength: 2000, 'data-testid': 'listing-description' }}
                />

                <Stack direction={{ xs: 'column', sm: 'row' }} spacing={2}>
                  <TextField
                    fullWidth
                    label={t('classifieds.form.priceReais')}
                    value={priceReais}
                    onChange={(e) => setPriceReais(e.target.value)}
                    inputProps={{ 'data-testid': 'listing-price' }}
                  />
                  <TextField
                    select
                    fullWidth
                    label={t('classifieds.form.condition')}
                    value={condition}
                    onChange={(e) => setCondition(e.target.value)}
                    inputProps={{ 'data-testid': 'listing-condition' }}
                  >
                    {CONDITIONS.map((c) => (
                      <MenuItem key={c} value={c}>
                        {t(`classifieds.condition.${c}` as MessageKey)}
                      </MenuItem>
                    ))}
                  </TextField>
                </Stack>

                <FormControlLabel
                  control={<Switch checked={acceptsTrade} onChange={(e) => setAcceptsTrade(e.target.checked)} />}
                  label={t('classifieds.form.acceptsTrade')}
                />

                {selectedCategory && selectedCategory.attributes.length > 0 && (
                  <Stack spacing={1.5}>
                    <Typography variant="subtitle2" fontWeight={700}>
                      {t('classifieds.attributesTitle')}
                    </Typography>
                    {selectedCategory.attributes.map((attr) =>
                      attr.type === 'list' && attr.options.length > 0 ? (
                        <TextField
                          key={attr.key}
                          select
                          required={attr.required}
                          label={attr.label}
                          value={attributes[attr.key] ?? ''}
                          onChange={(e) => setAttributes((prev) => ({ ...prev, [attr.key]: e.target.value }))}
                          inputProps={{ 'data-testid': `listing-attr-${attr.key}` }}
                        >
                          {attr.options.map((opt) => (
                            <MenuItem key={opt} value={opt}>
                              {opt}
                            </MenuItem>
                          ))}
                        </TextField>
                      ) : attr.type === 'boolean' ? (
                        <FormControlLabel
                          key={attr.key}
                          control={
                            <Switch
                              checked={attributes[attr.key] === 'true'}
                              onChange={(e) =>
                                setAttributes((prev) => ({ ...prev, [attr.key]: e.target.checked ? 'true' : 'false' }))
                              }
                            />
                          }
                          label={attr.label}
                        />
                      ) : (
                        <TextField
                          key={attr.key}
                          required={attr.required}
                          type={attr.type === 'number' ? 'number' : 'text'}
                          label={attr.label}
                          value={attributes[attr.key] ?? ''}
                          onChange={(e) => setAttributes((prev) => ({ ...prev, [attr.key]: e.target.value }))}
                          inputProps={{ 'data-testid': `listing-attr-${attr.key}` }}
                        />
                      ),
                    )}
                  </Stack>
                )}

                <Stack direction={{ xs: 'column', sm: 'row' }} spacing={2}>
                  <TextField
                    required
                    fullWidth
                    label={t('classifieds.form.district')}
                    value={district}
                    onChange={(e) => setDistrict(e.target.value)}
                    inputProps={{ 'data-testid': 'listing-district' }}
                  />
                  <TextField
                    required
                    fullWidth
                    label={t('classifieds.form.city')}
                    value={city}
                    onChange={(e) => setCity(e.target.value)}
                    inputProps={{ 'data-testid': 'listing-city' }}
                  />
                  <TextField
                    required
                    sx={{ width: { xs: '100%', sm: 100 } }}
                    label={t('classifieds.form.state')}
                    value={stateUf}
                    onChange={(e) => setStateUf(e.target.value.toUpperCase())}
                    inputProps={{ maxLength: 2, 'data-testid': 'listing-state' }}
                  />
                </Stack>

                <Alert severity="info" variant="outlined">
                  {t('classifieds.locationPrivacyNote')}
                </Alert>

                <Box>
                  <Button
                    type="submit"
                    variant="contained"
                    disabled={createMutation.isPending || updateMutation.isPending}
                    data-testid="listing-save-btn"
                  >
                    {listing ? t('classifieds.form.saveChanges') : t('classifieds.form.saveDraft')}
                  </Button>
                </Box>
              </Stack>
            </Box>
          </CardContent>
        </Card>

        {listing && (
          <Card variant="outlined" data-testid="listing-photos-card">
            <CardContent>
              <Stack spacing={2}>
                <Stack direction="row" justifyContent="space-between" alignItems="center" flexWrap="wrap" gap={1}>
                  <Box>
                    <Typography variant="h6" fontWeight={700}>
                      {t('classifieds.form.photosTitle', { count: listing.photos.length })}
                    </Typography>
                    <Typography variant="body2" color="text.secondary">
                      {t('classifieds.form.photosHelp')}
                    </Typography>
                  </Box>
                  <Button
                    component="label"
                    variant="outlined"
                    disabled={listing.photos.length >= 10 || uploadPhotoMutation.isPending}
                    data-testid="listing-upload-photo-btn"
                  >
                    {t('classifieds.form.addPhoto')}
                    <input
                      type="file"
                      accept="image/png,image/jpeg,image/webp"
                      hidden
                      data-testid="listing-photo-input"
                      onChange={(e) => {
                        const file = e.target.files?.[0];
                        e.target.value = '';
                        void handlePhotoUpload(file);
                      }}
                    />
                  </Button>
                </Stack>

                {listing.photos.length > 0 && (
                  <Stack direction="row" spacing={1.5} flexWrap="wrap" useFlexGap>
                    {listing.photos.map((photo, idx) => (
                      <Card key={photo.id} variant="outlined" sx={{ width: 140, overflow: 'hidden' }}>
                        <Box
                          component="img"
                          src={resolvePublicUrl(apiUrl, photo.thumbUrl) ?? ''}
                          alt={listing.title}
                          sx={{ width: '100%', height: 100, objectFit: 'cover', display: 'block', bgcolor: colors.surface.muted }}
                        />
                        <Stack spacing={0.5} sx={{ p: 1 }}>
                          {idx === 0 ? (
                            <Chip size="small" color="primary" label={t('classifieds.form.coverBadge')} />
                          ) : (
                            <Button size="small" onClick={() => void handleMakeCover(photo.id)}>
                              {t('classifieds.form.makeCover')}
                            </Button>
                          )}
                          <Button size="small" color="error" onClick={() => void handleRemovePhoto(photo.id)}>
                            {t('classifieds.form.removePhoto')}
                          </Button>
                        </Stack>
                      </Card>
                    ))}
                  </Stack>
                )}

                {listing.status !== 'published' && listing.status !== 'sold' && (
                  <Box>
                    <Button
                      variant="contained"
                      color="success"
                      disabled={listing.photos.length === 0 || publishMutation.isPending}
                      onClick={() => void handlePublish()}
                      data-testid="listing-publish-btn"
                    >
                      {t('classifieds.form.publishBtn')}
                    </Button>
                  </Box>
                )}
              </Stack>
            </CardContent>
          </Card>
        )}
      </Stack>
    </Container>
  );
}

export default function NewListingPage() {
  return (
    <Suspense>
      <NewListingInner />
    </Suspense>
  );
}
