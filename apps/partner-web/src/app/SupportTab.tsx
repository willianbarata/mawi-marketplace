'use client';

import { useState } from 'react';
import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import Card from '@mui/material/Card';
import CardContent from '@mui/material/CardContent';
import Chip from '@mui/material/Chip';
import Divider from '@mui/material/Divider';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { useQueryClient } from '@tanstack/react-query';
import { ApiError } from '@mawi-market/api-client';
import {
  getGetSellerSupportTicketQueryKey,
  getListSellerSupportTicketsQueryKey,
  postSellerSupportMessage,
  useGetSellerSupportTicket,
  useListSellerSupportTickets,
  type SupportTicketDto,
  type SupportTicketSummaryDto,
} from '@mawi-market/api-client/generated';
import { formatCents } from '@mawi-market/domain-ts';
import { t, type MessageKey } from '@mawi-market/i18n';

const k = (key: string) => key as MessageKey;

/** Aba Suporte no Portal do Parceiro (SPEC-SUP-001 §6.6). Papéis: dono, gerente e atendente. */
export function SupportTab() {
  const queryClient = useQueryClient();
  const tickets = useListSellerSupportTickets(undefined, { query: { retry: false } });
  const list = tickets.data?.status === 200 ? (tickets.data.data as SupportTicketSummaryDto[]) : [];
  const [selectedId, setSelectedId] = useState<string>();
  const activeId = selectedId && list.some((x) => x.id === selectedId) ? selectedId : list[0]?.id;
  const detail = useGetSellerSupportTicket(activeId ?? '', { query: { enabled: !!activeId, retry: false } });
  const ticket = detail.data?.status === 200 ? (detail.data.data as SupportTicketDto) : undefined;

  const [reply, setReply] = useState('');
  const [feedback, setFeedback] = useState<{ ok: boolean; text: string }>();
  const [busy, setBusy] = useState(false);

  async function send() {
    if (!ticket || !reply.trim()) return;
    setBusy(true);
    setFeedback(undefined);
    try {
      await postSellerSupportMessage(ticket.id, { body: reply.trim() });
      setReply('');
      await queryClient.invalidateQueries({ queryKey: getListSellerSupportTicketsQueryKey() });
      await queryClient.invalidateQueries({ queryKey: getGetSellerSupportTicketQueryKey(ticket.id) });
      setFeedback({ ok: true, text: t('support.messageSent') });
    } catch (e) {
      setFeedback({ ok: false, text: e instanceof ApiError ? e.message : t('common.error') });
    } finally {
      setBusy(false);
    }
  }

  return (
    <Stack spacing={2} data-testid="seller-support-tab">
      <Stack spacing={0.5}>
        <Typography variant="h6" fontWeight={700}>
          {t('support.seller.title')}
        </Typography>
        <Typography variant="body2" color="text.secondary">
          {t('support.seller.help')}
        </Typography>
      </Stack>

      {tickets.isLoading && <Typography color="text.secondary">{t('common.loading')}</Typography>}
      {tickets.error instanceof ApiError && <Alert severity="error">{tickets.error.message}</Alert>}
      {!tickets.isLoading && list.length === 0 && <Typography color="text.secondary">{t('support.empty')}</Typography>}

      <Stack spacing={1}>
        {list.map((item) => (
          <Card
            key={item.id}
            variant="outlined"
            data-testid="seller-support-item"
            sx={{ cursor: 'pointer', borderWidth: item.id === activeId ? 2 : 1 }}
            onClick={() => setSelectedId(item.id)}
          >
            <CardContent sx={{ py: 1.25, '&:last-child': { pb: 1.25 } }}>
              <Stack direction={{ xs: 'column', sm: 'row' }} justifyContent="space-between" spacing={1}>
                <Typography variant="body2" fontWeight={700}>
                  {t('support.orderTitle', { number: item.orderNumber, store: item.customerFirstName ?? t('reviews.anonymous') })} ·{' '}
                  {t(k(`support.reasons.${item.reason}`))}
                </Typography>
                <Stack direction="row" spacing={1} alignItems="center" flexWrap="wrap">
                  <Chip size="small" label={t(k(`support.status.${item.status}`))} color={item.status === 'resolved' ? 'success' : 'warning'} />
                  <Chip
                    size="small"
                    variant="outlined"
                    color={item.sellerRepliedAt ? 'success' : 'warning'}
                    label={item.sellerRepliedAt ? t('support.seller.replied') : t('support.seller.pendingReply')}
                  />
                </Stack>
              </Stack>
            </CardContent>
          </Card>
        ))}
      </Stack>

      {ticket && (
        <Card variant="outlined" data-testid="seller-support-detail">
          <CardContent>
            <Stack spacing={1.25}>
              <Stack direction="row" justifyContent="space-between" alignItems="center" flexWrap="wrap" spacing={1}>
                <Typography variant="subtitle1" fontWeight={700}>
                  {t('finance.orderNumber', { number: ticket.orderNumber })} · {t(k(`support.reasons.${ticket.reason}`))}
                </Typography>
                <Typography variant="caption" color="text.secondary">
                  {t('support.sellerDeadline', { date: new Date(ticket.sellerReplyDueAt).toLocaleString('pt-BR') })}
                </Typography>
              </Stack>
              {ticket.disputeFrozen && <Alert severity="warning">{t('support.disputeFrozen', { value: formatCents(ticket.disputedCents) })}</Alert>}
              {ticket.refundedCents > 0 && <Alert severity="info">{t('support.refundedTotal', { value: formatCents(ticket.refundedCents) })}</Alert>}
              <Divider />
              <Stack spacing={0.75}>
                {ticket.messages.map((m) => (
                  <Typography key={m.id} variant="body2">
                    <b>{m.authorLabel}:</b> {m.body}
                  </Typography>
                ))}
              </Stack>
              {!['resolved', 'closed'].includes(ticket.status) && (
                <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1}>
                  <TextField
                    size="small"
                    fullWidth
                    label={t('support.replyPlaceholder')}
                    value={reply}
                    onChange={(e) => setReply(e.target.value)}
                  />
                  <Button variant="contained" onClick={() => void send()} disabled={busy || !reply.trim()}>
                    {t('support.send')}
                  </Button>
                </Stack>
              )}
              {feedback && <Alert severity={feedback.ok ? 'success' : 'error'}>{feedback.text}</Alert>}
            </Stack>
          </CardContent>
        </Card>
      )}
    </Stack>
  );
}
