'use client';

import { useState } from 'react';
import Alert from '@mui/material/Alert';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Card from '@mui/material/Card';
import CardContent from '@mui/material/CardContent';
import Chip from '@mui/material/Chip';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useQueryClient } from '@tanstack/react-query';
import { ApiError } from '@mawi-market/api-client';
import {
  getListSellerPartnerConnectionsQueryKey,
  getListSellerPartnerWebhooksQueryKey,
  retrySellerPartnerWebhook,
  revokeSellerPartnerConnection,
  useListSellerPartnerConnections,
  useListSellerPartnerWebhooks,
  type StoreConnectionDto,
  type WebhookDeliveryDto,
} from '@mawi-market/api-client/generated';
import { t, type MessageKey } from '@mawi-market/i18n';

const k = (key: string) => key as MessageKey;

function messageOf(error: unknown): string {
  return error instanceof ApiError ? (error.problem.detail ?? error.message) : t('common.error');
}

/** Aba "Integrações" no Portal do Parceiro (SPEC-PRT-001, RN-INT-01..03). */
export function IntegrationsTab({ canEdit }: { canEdit: boolean }) {
  const queryClient = useQueryClient();
  const connectionsQuery = useListSellerPartnerConnections();
  const webhooksQuery = useListSellerPartnerWebhooks({ take: 30 });

  const [confirmingId, setConfirmingId] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [notice, setNotice] = useState<string>();
  const [error, setError] = useState<string>();

  const connections = (connectionsQuery.data?.data as StoreConnectionDto[] | undefined) ?? [];
  const deliveries = (webhooksQuery.data?.data as WebhookDeliveryDto[] | undefined) ?? [];

  async function refresh() {
    await Promise.all([
      queryClient.invalidateQueries({ queryKey: getListSellerPartnerConnectionsQueryKey() }),
      queryClient.invalidateQueries({ queryKey: getListSellerPartnerWebhooksQueryKey({ take: 30 }) }),
    ]);
  }

  async function disconnect(connectionId: string) {
    setBusy(true);
    setError(undefined);
    setNotice(undefined);
    try {
      await revokeSellerPartnerConnection(connectionId);
      setConfirmingId(null);
      setNotice(t('partners.portal.disconnectedNotice'));
      await refresh();
    } catch (e) {
      setError(messageOf(e));
    } finally {
      setBusy(false);
    }
  }

  async function retry(deliveryId: string) {
    setBusy(true);
    setError(undefined);
    setNotice(undefined);
    try {
      await retrySellerPartnerWebhook(deliveryId);
      setNotice(t('partners.portal.retriedNotice'));
      await refresh();
    } catch (e) {
      setError(messageOf(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Stack spacing={2.5} data-testid="integrations-tab">
      {notice && <Alert severity="success">{notice}</Alert>}
      {error && <Alert severity="error">{error}</Alert>}

      <Box>
        <Typography variant="h6" fontWeight={700}>
          {t('partners.portal.title')}
        </Typography>
        <Typography variant="body2" color="text.secondary" sx={{ mb: 1.5 }}>
          {t('partners.portal.help')}
        </Typography>
        {connections.length === 0 ? (
          <Typography color="text.secondary">{t('partners.portal.empty')}</Typography>
        ) : (
          <Stack spacing={1.5}>
            {connections.map((conn) => (
              <Card key={conn.id} variant="outlined" data-testid="partner-connection-card">
                <CardContent>
                  <Stack direction="row" justifyContent="space-between" alignItems="center" spacing={1} flexWrap="wrap" useFlexGap>
                    <Box>
                      <Typography fontWeight={700}>{conn.applicationName}</Typography>
                      <Typography variant="caption" color="text.secondary">
                        {t('partners.portal.connectedAt', { date: new Date(conn.connectedAt).toLocaleString('pt-BR') })}
                      </Typography>
                    </Box>
                    <Chip
                      size="small"
                      color={conn.status === 'active' ? 'success' : 'default'}
                      label={conn.status === 'active' ? t('partners.portal.statusActive') : t('partners.portal.statusRevoked')}
                    />
                  </Stack>
                  <Stack direction="row" spacing={0.5} flexWrap="wrap" useFlexGap sx={{ my: 1 }}>
                    {conn.grantedScopes.map((scope) => (
                      <Chip key={scope} size="small" variant="outlined" label={t(k(`partners.scopes.${scope}`))} />
                    ))}
                  </Stack>
                  {canEdit && conn.status === 'active' && (
                    confirmingId === conn.id ? (
                      <Alert
                        severity="warning"
                        action={
                          <Stack direction="row" spacing={1}>
                            <Button size="small" onClick={() => setConfirmingId(null)} disabled={busy}>
                              {t('common.cancel')}
                            </Button>
                            <Button
                              size="small"
                              color="error"
                              variant="contained"
                              disabled={busy}
                              data-testid="confirm-disconnect-partner"
                              onClick={() => void disconnect(conn.id)}
                            >
                              {t('partners.portal.disconnect')}
                            </Button>
                          </Stack>
                        }
                      >
                        {t('partners.portal.disconnectConfirm', { app: conn.applicationName })}
                      </Alert>
                    ) : (
                      <Button
                        size="small"
                        color="error"
                        variant="outlined"
                        disabled={busy}
                        data-testid="disconnect-partner-btn"
                        onClick={() => setConfirmingId(conn.id)}
                      >
                        {t('partners.portal.disconnect')}
                      </Button>
                    )
                  )}
                </CardContent>
              </Card>
            ))}
          </Stack>
        )}
      </Box>

      <Box>
        <Typography variant="h6" fontWeight={700} gutterBottom>
          {t('partners.portal.webhooksTitle')}
        </Typography>
        {deliveries.length === 0 ? (
          <Typography color="text.secondary">{t('partners.portal.webhooksEmpty')}</Typography>
        ) : (
          <Stack spacing={1}>
            {deliveries.map((d) => (
              <Card key={d.id} variant="outlined" data-testid="partner-webhook-row">
                <CardContent sx={{ py: 1.5, '&:last-child': { pb: 1.5 } }}>
                  <Stack direction="row" justifyContent="space-between" alignItems="center" spacing={1} flexWrap="wrap" useFlexGap>
                    <Box>
                      <Typography variant="body2" fontWeight={600}>
                        {d.applicationName} ·{' '}
                        {t('partners.portal.deliveryMeta', {
                          event: d.eventType,
                          status: d.status,
                          http: d.lastHttpStatus ?? '—',
                          attempts: d.attemptCount,
                          max: d.maxAttempts,
                        })}
                      </Typography>
                      <Typography variant="caption" color="text.secondary">
                        {new Date(d.createdAt).toLocaleString('pt-BR')}
                        {d.lastError ? ` · ${d.lastError}` : ''}
                      </Typography>
                    </Box>
                    <Stack direction="row" spacing={1} alignItems="center">
                      <Chip
                        size="small"
                        color={d.status === 'delivered' ? 'success' : d.status === 'failed' ? 'error' : 'warning'}
                        label={d.status}
                      />
                      {canEdit && (d.status === 'failed' || d.status === 'pending') && (
                        <Button size="small" variant="outlined" disabled={busy} onClick={() => void retry(d.id)}>
                          {t('partners.portal.retry')}
                        </Button>
                      )}
                    </Stack>
                  </Stack>
                </CardContent>
              </Card>
            ))}
          </Stack>
        )}
      </Box>
    </Stack>
  );
}
