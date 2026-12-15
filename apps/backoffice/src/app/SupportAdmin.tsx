'use client';

import { useState } from 'react';
import Alert from '@mui/material/Alert';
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
import { ApiError } from '@mawi-market/api-client';
import {
  getGetAdminSupportTicketQueryKey,
  getListAdminSupportTicketsQueryKey,
  postAdminSupportMessage,
  refundAdminSupportTicket,
  resolveAdminSupportTicket,
  useGetAdminSupportTicket,
  useListAdminSupportTickets,
  type SupportTicketDto,
  type SupportTicketSummaryDto,
} from '@mawi-market/api-client/generated';
import { formatCents, parseToCents } from '@mawi-market/domain-ts';
import { t, type MessageKey } from '@mawi-market/i18n';

const k = (key: string) => key as MessageKey;

/** Aba Suporte do Backoffice (SPEC-SUP-001 §6.6): fila por SLA, notas internas, reembolso auditado e resolução. */
export function SupportAdmin() {
  const queryClient = useQueryClient();
  const tickets = useListAdminSupportTickets(undefined, { query: { retry: false } });

  const [selectedId, setSelectedId] = useState<string>();
  const [reply, setReply] = useState('');
  const [internal, setInternal] = useState(false);
  const [refundAmount, setRefundAmount] = useState('');
  const [refundReason, setRefundReason] = useState('');
  const [closeAfterRefund, setCloseAfterRefund] = useState(true);
  const [resolution, setResolution] = useState<'favor_customer' | 'favor_seller' | 'partial_refund'>('favor_customer');
  const [resolutionNote, setResolutionNote] = useState('');
  const [feedback, setFeedback] = useState<{ ok: boolean; text: string }>();

  const forbidden = tickets.error instanceof ApiError && tickets.error.status === 403;
  const list = tickets.data?.status === 200 ? (tickets.data.data as SupportTicketSummaryDto[]) : [];
  const activeId = selectedId && list.some((x) => x.id === selectedId) ? selectedId : list[0]?.id;
  const detail = useGetAdminSupportTicket(activeId ?? '', { query: { enabled: !!activeId && !forbidden, retry: false } });
  const ticket = detail.data?.status === 200 ? (detail.data.data as SupportTicketDto) : undefined;

  if (forbidden) {
    return <Alert severity="warning">{t('support.admin.noAccess')}</Alert>;
  }

  async function refresh(id: string) {
    await queryClient.invalidateQueries({ queryKey: getListAdminSupportTicketsQueryKey() });
    await queryClient.invalidateQueries({ queryKey: getGetAdminSupportTicketQueryKey(id) });
  }

  async function sendMessage() {
    if (!ticket || !reply.trim()) return;
    setFeedback(undefined);
    try {
      await postAdminSupportMessage(ticket.id, { body: reply.trim(), internal });
      setReply('');
      setInternal(false);
      await refresh(ticket.id);
      setFeedback({ ok: true, text: t('support.messageSent') });
    } catch (e) {
      setFeedback({ ok: false, text: e instanceof ApiError ? e.message : t('common.error') });
    }
  }

  async function submitRefund() {
    if (!ticket) return;
    setFeedback(undefined);
    try {
      const amountCents = parseToCents(refundAmount) ?? 0;
      await refundAdminSupportTicket(ticket.id, {
        amountCents,
        reason: refundReason.trim(),
        closeTicket: closeAfterRefund,
      });
      setRefundAmount('');
      setRefundReason('');
      await refresh(ticket.id);
      setFeedback({ ok: true, text: t('support.admin.refundDone', { value: formatCents(amountCents) }) });
    } catch (e) {
      setFeedback({ ok: false, text: e instanceof ApiError ? e.message : t('common.error') });
    }
  }

  async function submitResolve() {
    if (!ticket) return;
    setFeedback(undefined);
    try {
      await resolveAdminSupportTicket(ticket.id, { resolution, note: resolutionNote.trim() || null });
      setResolutionNote('');
      await refresh(ticket.id);
      setFeedback({ ok: true, text: t('support.admin.resolvedDone') });
    } catch (e) {
      setFeedback({ ok: false, text: e instanceof ApiError ? e.message : t('common.error') });
    }
  }

  return (
    <Stack spacing={2} data-testid="admin-support">
      <Typography variant="h6" fontWeight={700}>
        {t('support.admin.title')}
      </Typography>
      {feedback && (
        <Alert severity={feedback.ok ? 'success' : 'error'} data-testid="admin-support-feedback">
          {feedback.text}
        </Alert>
      )}
      {tickets.isLoading && <Typography color="text.secondary">{t('common.loading')}</Typography>}
      {!tickets.isLoading && list.length === 0 && <Typography color="text.secondary">{t('support.empty')}</Typography>}

      <Stack spacing={1}>
        {list.map((item) => (
          <Card
            key={item.id}
            variant="outlined"
            data-testid="admin-support-item"
            sx={{ cursor: 'pointer', borderWidth: item.id === activeId ? 2 : 1 }}
            onClick={() => setSelectedId(item.id)}
          >
            <CardContent sx={{ py: 1.25, '&:last-child': { pb: 1.25 } }}>
              <Stack direction={{ xs: 'column', sm: 'row' }} justifyContent="space-between" spacing={1}>
                <Typography variant="body2" fontWeight={700}>
                  {t('support.orderTitle', { number: item.orderNumber, store: item.sellerName })} · {t(k(`support.reasons.${item.reason}`))}
                </Typography>
                <Stack direction="row" spacing={1} alignItems="center" flexWrap="wrap">
                  {item.slaBreached && <Chip size="small" color="error" label={t('support.slaBreached')} />}
                  <Chip size="small" label={t(k(`support.status.${item.status}`))} color={item.status === 'resolved' ? 'success' : 'warning'} />
                  <Typography variant="caption" color="text.secondary">
                    {formatCents(item.orderTotalCents)}
                  </Typography>
                </Stack>
              </Stack>
            </CardContent>
          </Card>
        ))}
      </Stack>

      {ticket && (
        <Card variant="outlined" data-testid="admin-support-detail">
          <CardContent>
            <Stack spacing={1.5}>
              <Stack direction="row" justifyContent="space-between" alignItems="center" flexWrap="wrap" spacing={1}>
                <Typography variant="subtitle1" fontWeight={700}>
                  {t('support.orderTitle', { number: ticket.orderNumber, store: ticket.sellerName })} · {formatCents(ticket.orderTotalCents)} ({ticket.paymentMethod})
                </Typography>
                <Chip size="small" label={t(k(`support.resolutions.${ticket.resolution}`))} />
              </Stack>
              {ticket.disputeFrozen && <Alert severity="warning">{t('support.disputeFrozen', { value: formatCents(ticket.disputedCents) })}</Alert>}
              {ticket.refundedCents > 0 && <Alert severity="info">{t('support.refundedTotal', { value: formatCents(ticket.refundedCents) })}</Alert>}

              <Divider />
              <Stack spacing={0.75}>
                {ticket.messages.map((m) => (
                  <Stack key={m.id} direction="row" spacing={1} alignItems="baseline">
                    {m.internal && <Chip size="small" variant="outlined" label={t('support.internalBadge')} />}
                    <Typography variant="body2">
                      <b>{m.authorLabel}:</b> {m.body}
                    </Typography>
                  </Stack>
                ))}
              </Stack>

              {!['resolved', 'closed'].includes(ticket.status) && (
                <>
                  <Divider />
                  <Stack spacing={1}>
                    <TextField size="small" label={t('support.replyPlaceholder')} value={reply} onChange={(e) => setReply(e.target.value)} multiline />
                    <Stack direction="row" spacing={1} alignItems="center">
                      <FormControlLabel
                        control={<Checkbox checked={internal} onChange={(e) => setInternal(e.target.checked)} />}
                        label={t('support.internalNote')}
                      />
                      <Button variant="outlined" onClick={() => void sendMessage()} disabled={!reply.trim()} data-testid="admin-send-message">
                        {t('support.send')}
                      </Button>
                    </Stack>
                  </Stack>

                  <Divider />
                  <Typography variant="subtitle2" fontWeight={700}>
                    {t('support.admin.refundTitle')}
                  </Typography>
                  <Stack spacing={1} sx={{ maxWidth: 480 }}>
                    <TextField size="small" label={t('support.admin.refundAmount')} value={refundAmount} onChange={(e) => setRefundAmount(e.target.value)} />
                    <TextField size="small" label={t('support.admin.refundReason')} value={refundReason} onChange={(e) => setRefundReason(e.target.value)} />
                    <FormControlLabel
                      control={<Checkbox checked={closeAfterRefund} onChange={(e) => setCloseAfterRefund(e.target.checked)} />}
                      label={t('support.admin.closeAfterRefund')}
                    />
                    <Button
                      variant="contained"
                      onClick={() => void submitRefund()}
                      disabled={!refundAmount || refundReason.trim().length < 5}
                      sx={{ alignSelf: 'flex-start' }}
                      data-testid="admin-refund-ticket-btn"
                    >
                      {t('support.admin.refundBtn')}
                    </Button>
                  </Stack>

                  <Divider />
                  <Typography variant="subtitle2" fontWeight={700}>
                    {t('support.admin.resolveTitle')}
                  </Typography>
                  <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1} alignItems={{ sm: 'center' }}>
                    <TextField
                      select
                      size="small"
                      label={t('support.admin.resolution')}
                      value={resolution}
                      onChange={(e) => setResolution(e.target.value as 'favor_customer' | 'favor_seller' | 'partial_refund')}
                      sx={{ minWidth: 200 }}
                    >
                      <MenuItem value="favor_customer">{t('support.resolutions.favor_customer')}</MenuItem>
                      <MenuItem value="favor_seller">{t('support.resolutions.favor_seller')}</MenuItem>
                      <MenuItem value="partial_refund">{t('support.resolutions.partial_refund')}</MenuItem>
                    </TextField>
                    <TextField size="small" label={t('support.admin.resolutionNote')} value={resolutionNote} onChange={(e) => setResolutionNote(e.target.value)} fullWidth />
                    <Button variant="outlined" onClick={() => void submitResolve()} data-testid="admin-resolve-ticket-btn">
                      {t('support.admin.resolveBtn')}
                    </Button>
                  </Stack>
                </>
              )}
            </Stack>
          </CardContent>
        </Card>
      )}
    </Stack>
  );
}
