'use client';

import { useState } from 'react';
import Alert from '@mui/material/Alert';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Card from '@mui/material/Card';
import CardContent from '@mui/material/CardContent';
import Chip from '@mui/material/Chip';
import List from '@mui/material/List';
import ListItemButton from '@mui/material/ListItemButton';
import ListItem from '@mui/material/ListItem';
import ListItemText from '@mui/material/ListItemText';
import MenuItem from '@mui/material/MenuItem';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { useQueryClient } from '@tanstack/react-query';
import { ApiError, apiUrl, openBlob } from '@mawi-market/api-client';
import {
  approveSeller,
  approveSellerLicense,
  getSellerLicenseDocumentForReview,
  getGetSellerForReviewQueryKey,
  rejectSeller,
  rejectSellerLicense,
  requestSellerChanges,
  suspendSeller,
  useGetSellerForReview,
  useListAuditTrail,
  useListSellersForReview,
} from '@mawi-market/api-client/generated';
import type { PagedResultOfAuditEntryDto } from '@mawi-market/api-client/generated';
import { t, type MessageKey } from '@mawi-market/i18n';
import { colors } from '@mawi-market/tokens';
import { AuditTrailList } from '@mawi-market/ui';

const k = (key: string) => key as MessageKey;
const statuses = ['in_review', 'changes_requested', 'approved', 'rejected', 'suspended', 'draft'] as const;
const formatDate = (iso: string) => new Date(iso).toLocaleString('pt-BR');

function messageOf(error: unknown): string {
  return error instanceof ApiError ? error.message : t('common.error');
}

/** Fila de revisão de lojas (SPEC-SEL-001 RN-SEL-04, §6.6): lista por situação e decisão com motivo. */
export function SellerReview() {
  const queryClient = useQueryClient();
  const [status, setStatus] = useState<string>('in_review');
  const [selected, setSelected] = useState<string>();
  const queue = useListSellersForReview({ status });

  if (queue.error instanceof ApiError && queue.error.status === 403) {
    return <Alert severity="warning">{t('review.noAccess')}</Alert>;
  }

  if (selected) {
    return (
      <SellerDetail
        id={selected}
        onBack={() => {
          setSelected(undefined);
          void queryClient.invalidateQueries({
            predicate: (q) => String(q.queryKey[0]).startsWith('/api/v1/admin/sellers'),
          });
        }}
      />
    );
  }

  const items = queue.data?.data ?? [];
  return (
    <Stack spacing={2}>
      <TextField
        select
        label={t('review.filter')}
        value={status}
        onChange={(e) => setStatus(e.target.value)}
        size="small"
        sx={{ maxWidth: 260 }}
      >
        {statuses.map((s) => (
          <MenuItem key={s} value={s}>
            {t(k(`store.statusShort.${s}`))}
          </MenuItem>
        ))}
        <MenuItem value="all">{t('review.all')}</MenuItem>
      </TextField>
      {items.length === 0 && !queue.isLoading ? (
        <Typography color="text.secondary">{t('review.empty')}</Typography>
      ) : (
        <List disablePadding>
          {items.map((s) => (
            <ListItemButton key={s.id} divider onClick={() => setSelected(s.id)}>
              <ListItemText
                primary={`${s.tradeName} · ${s.cnpj}`}
                secondary={`${s.legalName}${s.city ? ` · ${s.city}` : ''}${s.submittedAt ? ` · ${t('review.submittedAt', { date: formatDate(s.submittedAt) })}` : ''}`}
              />
              <Chip size="small" label={t(k(`store.statusShort.${s.status}`))} />
            </ListItemButton>
          ))}
        </List>
      )}
    </Stack>
  );
}

function SellerDetail({ id, onBack }: { id: string; onBack: () => void }) {
  const queryClient = useQueryClient();
  const detail = useGetSellerForReview(id);
  const trail = useListAuditTrail({ sellerId: id }, { query: { retry: false } });
  const [reason, setReason] = useState('');
  const [error, setError] = useState<string>();
  const d = detail.data?.data;
  if (!d) return null;
  const s = d.seller;

  async function run(action: () => Promise<unknown>) {
    setError(undefined);
    try {
      await action();
      setReason('');
      await queryClient.invalidateQueries({ queryKey: getGetSellerForReviewQueryKey(id) });
      // A trilha chega pelo Outbox em alguns segundos.
      setTimeout(() => void trail.refetch(), 3000);
    } catch (e) {
      setError(messageOf(e));
    }
  }

  const body = { reason: reason || null };
  return (
    <Stack spacing={2}>
      <Button onClick={onBack} sx={{ alignSelf: 'flex-start' }}>
        ← {t('review.back')}
      </Button>
      <Card variant="outlined">
        <CardContent>
          <Stack direction="row" spacing={1} alignItems="center">
            <Typography variant="h5" fontWeight={800}>
              {s.tradeName}
            </Typography>
            <Chip size="small" label={t(k(`store.statusShort.${s.status}`))} />
          </Stack>
          <Typography color="text.secondary">
            {s.legalName} · {t('store.cnpj')} {s.cnpj}
            {d.cnae ? ` · CNAE ${d.cnae}` : ''}
          </Typography>
          <Typography sx={{ mt: 1 }}>
            {d.address
              ? `${d.address.street}, ${d.address.number}${d.address.complement ? ` - ${d.address.complement}` : ''} - ${d.address.district}, ${d.address.city}/${d.address.state} - ${d.address.zipCode}`
              : '—'}
          </Typography>
          <Typography>
            {d.publicPhone ?? '—'} · {t('review.members', { count: d.memberCount })}
          </Typography>
        </CardContent>
      </Card>

      <Card variant="outlined" data-testid="review-branding">
        <CardContent>
          <Typography fontWeight={700} sx={{ mb: 1.5 }}>
            {t('store.branding.title')}
          </Typography>
          <Stack direction={{ xs: 'column', sm: 'row' }} spacing={2} alignItems="flex-start">
            <Box>
              <Typography variant="caption" color="text.secondary" display="block" sx={{ mb: 0.5 }}>
                {t('store.branding.logo')}
              </Typography>
              {d.logoThumbUrl || d.logoUrl ? (
                <Box
                  component="img"
                  src={apiUrl(d.logoThumbUrl ?? d.logoUrl!)}
                  alt={t('store.branding.logoAlt', { name: s.tradeName })}
                  data-testid="review-logo"
                  sx={{
                    width: 72,
                    height: 72,
                    borderRadius: 1.5,
                    objectFit: 'cover',
                    border: 1,
                    borderColor: colors.surface.border,
                    bgcolor: colors.surface.muted,
                  }}
                />
              ) : (
                <Typography variant="body2" color="text.secondary">
                  {t('store.branding.emptyLogo')}
                </Typography>
              )}
            </Box>
            <Box sx={{ flex: 1, minWidth: 0 }}>
              <Typography variant="caption" color="text.secondary" display="block" sx={{ mb: 0.5 }}>
                {t('store.branding.cover')}
              </Typography>
              {d.coverThumbUrl || d.coverUrl ? (
                <Box
                  component="img"
                  src={apiUrl(d.coverThumbUrl ?? d.coverUrl!)}
                  alt={t('store.branding.coverAlt', { name: s.tradeName })}
                  data-testid="review-cover"
                  sx={{
                    width: '100%',
                    maxWidth: 360,
                    height: 108,
                    borderRadius: 1.5,
                    objectFit: 'cover',
                    border: 1,
                    borderColor: colors.surface.border,
                    bgcolor: colors.surface.muted,
                  }}
                />
              ) : (
                <Typography variant="body2" color="text.secondary">
                  {t('store.branding.emptyCover')}
                </Typography>
              )}
            </Box>
          </Stack>
        </CardContent>
      </Card>

      {d.licenses.length > 0 && (
        <Card variant="outlined">
          <CardContent>
            <Typography fontWeight={700}>{t('store.tabs.licenses')}</Typography>
            <List disablePadding>
              {d.licenses.map((l) => (
                <ListItem
                  key={l.id}
                  divider
                  secondaryAction={
                    <Stack direction="row" spacing={1}>
                      {l.hasDocument && (
                        <Button
                          size="small"
                          onClick={async () =>
                            openBlob(
                              (await getSellerLicenseDocumentForReview(id, l.id)).data as unknown as Blob,
                              'licenca',
                            )
                          }
                        >
                          {t('store.viewDocument')}
                        </Button>
                      )}
                      {l.status === 'in_review' && (
                        <Stack direction="row" spacing={1}>
                          <Button
                            size="small"
                            variant="contained"
                            onClick={() => void run(() => approveSellerLicense(id, l.id))}
                          >
                            {t('review.approveLicense')}
                          </Button>
                          <Button
                            size="small"
                            color="error"
                            onClick={() => void run(() => rejectSellerLicense(id, l.id, body))}
                          >
                            {t('review.rejectLicense')}
                          </Button>
                        </Stack>
                      )}
                    </Stack>
                  }
                >
                  <ListItemText
                    primary={`${t(k(`store.licenseTypes.${l.type}`))} · ${l.number}`}
                    secondary={`${new Date(`${l.validUntil}T12:00:00`).toLocaleDateString('pt-BR')} · ${t(k(`store.licenseStatus.${l.status}`))}${l.hasDocument ? '' : ` · ${t('store.noDocument')}`}`}
                  />
                </ListItem>
              ))}
            </List>
          </CardContent>
        </Card>
      )}

      <Card variant="outlined">
        <CardContent>
          <Stack spacing={1.5}>
            <TextField
              label={t('review.reason')}
              value={reason}
              onChange={(e) => setReason(e.target.value)}
              multiline
              minRows={2}
            />
            <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1}>
              {s.status === 'in_review' && (
                <>
                  <Button
                    variant="contained"
                    color="success"
                    onClick={() => void run(() => approveSeller(id, { reason: null }))}
                  >
                    {t('review.approve')}
                  </Button>
                  <Button variant="outlined" onClick={() => void run(() => requestSellerChanges(id, body))}>
                    {t('review.requestChanges')}
                  </Button>
                  <Button variant="outlined" color="error" onClick={() => void run(() => rejectSeller(id, body))}>
                    {t('review.reject')}
                  </Button>
                </>
              )}
              {s.status === 'approved' && (
                <Button variant="outlined" color="error" onClick={() => void run(() => suspendSeller(id, body))}>
                  {t('review.suspend')}
                </Button>
              )}
            </Stack>
            {error && <Alert severity="error">{error}</Alert>}
          </Stack>
        </CardContent>
      </Card>

      {d.decisions.length > 0 && (
        <Card variant="outlined">
          <CardContent>
            <Typography fontWeight={700}>{t('review.decisions')}</Typography>
            <List disablePadding>
              {d.decisions.map((dec) => (
                <ListItem key={`${dec.decidedAt}-${dec.decision}`} divider>
                  <ListItemText
                    primary={`${t(k(`review.decisionNames.${dec.decision}`))}${dec.reason ? `: ${dec.reason}` : ''}`}
                    secondary={formatDate(dec.decidedAt)}
                  />
                </ListItem>
              ))}
            </List>
          </CardContent>
        </Card>
      )}
      {trail.isSuccess && (
        <Card variant="outlined">
          <CardContent>
            <Typography fontWeight={700}>{t('audit.trail')}</Typography>
            <AuditTrailList entries={(trail.data.data as PagedResultOfAuditEntryDto).items ?? []} />
          </CardContent>
        </Card>
      )}
    </Stack>
  );
}
