'use client';

import { useState } from 'react';
import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import Card from '@mui/material/Card';
import CardContent from '@mui/material/CardContent';
import Chip from '@mui/material/Chip';
import Divider from '@mui/material/Divider';
import MenuItem from '@mui/material/MenuItem';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { useQueryClient } from '@tanstack/react-query';
import { ApiError, openBlob } from '@mawi-market/api-client';
import {
  approveCourier,
  getCourierDocumentFile,
  getListAdminCouriersQueryKey,
  getListAdminCourierWithdrawalsQueryKey,
  processCourierExpirations,
  rejectCourier,
  suspendCourier,
  useListAdminCouriers,
  useListAdminCourierWithdrawals,
  type CourierPayoutDto,
  type CourierProfileDto,
} from '@mawi-market/api-client/generated';
import { formatCents } from '@mawi-market/domain-ts';
import { t, type MessageKey } from '@mawi-market/i18n';

const k = (key: string) => key as MessageKey;
const statusOptions = [
  'pending_review',
  'approved',
  'suspended_document_expired',
  'suspended_manual',
  'rejected',
  'draft',
  '',
] as const;

function errMsg(err: unknown): string {
  if (err instanceof ApiError) return err.message;
  return err instanceof Error ? err.message : t('common.error');
}

/** Backoffice: revisão de entregadores da Rede MAWI, documentos com validade (RN-LOG-07) e saques Pix (SPEC-LOG-001/003). */
export function CouriersAdmin() {
  const queryClient = useQueryClient();
  const [statusFilter, setStatusFilter] = useState<string>('pending_review');
  const [reasons, setReasons] = useState<Record<string, string>>({});
  const [notice, setNotice] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);

  const queryParams = statusFilter ? { status: statusFilter } : undefined;
  const couriersQuery = useListAdminCouriers(queryParams, { query: { retry: false } });
  const withdrawalsQuery = useListAdminCourierWithdrawals({ limit: 50 }, { query: { retry: false } });

  if (couriersQuery.error instanceof ApiError && couriersQuery.error.status === 403) {
    return <Alert severity="warning">{t('couriers.admin.noAccess')}</Alert>;
  }

  const couriers = couriersQuery.data?.status === 200 ? (couriersQuery.data.data as CourierProfileDto[]) : [];
  const withdrawals = withdrawalsQuery.data?.status === 200 ? (withdrawalsQuery.data.data as CourierPayoutDto[]) : [];

  const refresh = () => {
    void queryClient.invalidateQueries({ queryKey: getListAdminCouriersQueryKey(queryParams) });
    void queryClient.invalidateQueries({ queryKey: getListAdminCourierWithdrawalsQueryKey({ limit: 50 }) });
  };

  const run = async (fn: () => Promise<unknown>, customNotice?: string) => {
    setError(null);
    setNotice(null);
    try {
      await fn();
      setNotice(customNotice ?? t('couriers.admin.actionSuccess'));
      refresh();
    } catch (err) {
      setError(errMsg(err));
    }
  };

  return (
    <Stack spacing={3} data-testid="couriers-admin">
      <Stack direction="row" justifyContent="space-between" alignItems="center" flexWrap="wrap" useFlexGap spacing={2}>
        <Typography variant="h5" fontWeight={800}>
          {t('couriers.admin.title')}
        </Typography>
        <Button
          variant="outlined"
          color="warning"
          data-testid="courier-process-expirations-btn"
          onClick={() =>
            void (async () => {
              setError(null);
              setNotice(null);
              try {
                const res = await processCourierExpirations();
                const count = res.status === 200 ? res.data.suspendedCount : 0;
                setNotice(t('couriers.admin.expirationsDone', { count }));
                refresh();
              } catch (err) {
                setError(errMsg(err));
              }
            })()
          }
        >
          {t('couriers.admin.processExpirations')}
        </Button>
      </Stack>

      {error && <Alert severity="error">{error}</Alert>}
      {notice && <Alert severity="success">{notice}</Alert>}

      <TextField
        select
        size="small"
        label={t('couriers.admin.filterStatus')}
        value={statusFilter}
        onChange={(e) => setStatusFilter(e.target.value)}
        sx={{ maxWidth: 280 }}
      >
        {statusOptions.map((opt) => (
          <MenuItem key={opt || 'all'} value={opt}>
            {opt ? t(k(`couriers.status.${opt}`)) : t('couriers.admin.statusAll')}
          </MenuItem>
        ))}
      </TextField>

      {couriers.length === 0 ? (
        <Typography color="text.secondary">{t('couriers.admin.empty')}</Typography>
      ) : (
        <Stack spacing={2}>
          {couriers.map((c) => (
            <Card key={c.id} variant="outlined" data-testid="courier-profile-card">
              <CardContent>
                <Stack spacing={1.25}>
                  <Stack direction="row" spacing={1} alignItems="center" flexWrap="wrap" useFlexGap>
                    <Typography variant="subtitle1" fontWeight={700}>
                      {c.fullName}
                    </Typography>
                    <Chip size="small" label={t(k(`couriers.status.${c.status}`))} color={c.status === 'approved' ? 'success' : c.status.startsWith('suspended') ? 'error' : 'info'} />
                    <Chip size="small" variant="outlined" label={t(k(`couriers.vehicle.${c.vehicleType}`))} />
                    <Chip size="small" variant="outlined" color={c.isOnline ? 'success' : 'default'} label={c.isOnline ? t('couriers.admin.onlineBadge') : t('couriers.admin.offlineBadge')} />
                  </Stack>

                  <Typography variant="body2" color="text.secondary">
                    {`${c.city} - ${c.state} · CPF ${c.cpfMasked}${c.vehiclePlate ? ` · ${c.vehicleModel ?? ''} (${c.vehiclePlate})` : ''}`}
                  </Typography>

                  <Typography variant="caption" color="text.secondary">
                    {t('couriers.admin.metricsLine', {
                      deliveries: c.completedDeliveriesCount,
                      rating: c.ratingAverage.toFixed(1),
                      acceptance: Math.round(c.acceptanceRate * 100),
                    })}
                  </Typography>

                  {c.rejectionReason && <Alert severity="warning">{c.rejectionReason}</Alert>}

                  <Stack direction="row" spacing={1} flexWrap="wrap" useFlexGap>
                    {c.documents.map((doc) => (
                      <Button
                        key={doc.id}
                        size="small"
                        variant="outlined"
                        onClick={async () => {
                          try {
                            const res = await getCourierDocumentFile(c.id, doc.id);
                            if (res.status === 200) {
                              openBlob(res.data as unknown as Blob, `${doc.kind}.bin`);
                            }
                          } catch (err) {
                            setError(errMsg(err));
                          }
                        }}
                      >
                        {`${t(k(`couriers.docKind.${doc.kind}`))} (${doc.expiresAt ? t('couriers.admin.expiresAt', { date: new Date(doc.expiresAt).toLocaleDateString('pt-BR') }) : t('couriers.admin.noExpiration')})`}
                      </Button>
                    ))}
                  </Stack>

                  <TextField
                    size="small"
                    label={t('couriers.admin.reasonLabel')}
                    value={reasons[c.id] ?? ''}
                    onChange={(e) => setReasons((prev) => ({ ...prev, [c.id]: e.target.value }))}
                  />

                  <Stack direction="row" spacing={1} flexWrap="wrap" useFlexGap>
                    {c.status === 'pending_review' && (
                      <>
                        <Button
                          size="small"
                          variant="contained"
                          color="success"
                          data-testid="courier-approve-btn"
                          onClick={() => void run(() => approveCourier(c.id))}
                        >
                          {t('couriers.admin.approve')}
                        </Button>
                        <Button
                          size="small"
                          variant="outlined"
                          color="warning"
                          data-testid="courier-reject-btn"
                          onClick={() =>
                            void run(() =>
                              rejectCourier(c.id, {
                                reason: reasons[c.id]?.trim() || 'Documentação pendente de correção.',
                              }),
                            )
                          }
                        >
                          {t('couriers.admin.reject')}
                        </Button>
                      </>
                    )}
                    {c.status === 'approved' && (
                      <Button
                        size="small"
                        variant="outlined"
                        color="error"
                        data-testid="courier-suspend-btn"
                        onClick={() =>
                          void run(() =>
                            suspendCourier(c.id, {
                              reason: reasons[c.id]?.trim() || 'Suspensão preventiva pela operação.',
                            }),
                          )
                        }
                      >
                        {t('couriers.admin.suspend')}
                      </Button>
                    )}
                  </Stack>
                </Stack>
              </CardContent>
            </Card>
          ))}
        </Stack>
      )}

      <Divider />

      <Stack spacing={1.5} data-testid="courier-withdrawals-list">
        <Typography variant="h6" fontWeight={700}>
          {t('couriers.admin.withdrawalsTitle')}
        </Typography>
        {withdrawals.length === 0 ? (
          <Typography color="text.secondary">{t('couriers.admin.withdrawalsEmpty')}</Typography>
        ) : (
          withdrawals.map((w) => (
            <Card key={w.id} variant="outlined">
              <CardContent sx={{ py: 1.5 }}>
                <Stack direction="row" justifyContent="space-between" alignItems="center" flexWrap="wrap" useFlexGap>
                  <Typography variant="body2" fontWeight={700}>
                    {`${formatCents(w.amountCents)} · Pix ${w.pixKeyMasked}`}
                  </Typography>
                  <Chip
                    size="small"
                    color={w.status === 'completed' ? 'success' : w.status === 'failed' ? 'error' : 'info'}
                    label={t(k(`courierNet.wallet.payoutStatus.${w.status}`))}
                  />
                </Stack>
                <Typography variant="caption" color="text.secondary">
                  {`${new Date(w.createdAt).toLocaleString('pt-BR')}${w.externalRef ? ` · Ref: ${w.externalRef}` : ''}${w.failureReason ? ` · ${w.failureReason}` : ''}`}
                </Typography>
              </CardContent>
            </Card>
          ))
        )}
      </Stack>
    </Stack>
  );
}
