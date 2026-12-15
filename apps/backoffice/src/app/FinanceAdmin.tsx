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
  approveAdminFinanceAdjustment,
  getListAdminFinanceAdjustmentsQueryKey,
  getListAdminFinanceDebitsQueryKey,
  issueAdminCommissionInvoice,
  reconcileAdminFinanceMonth,
  rejectAdminFinanceAdjustment,
  requestAdminFinanceAdjustment,
  settleAdminFinanceDebit,
  useListAdminFinanceAdjustments,
  useListAdminFinanceDebits,
  type CommissionInvoiceDto2,
  type ManualAdjustmentDto,
  type ReconciliationDto,
} from '@mawi-market/api-client/generated';
import { formatCents, parseToCents } from '@mawi-market/domain-ts';
import { t, type MessageKey } from '@mawi-market/i18n';

const k = (key: string) => key as MessageKey;

function currentYearMonth(): string {
  const now = new Date();
  return `${now.getFullYear()}-${String(now.getMonth() + 1).padStart(2, '0')}`;
}

/** Aba Financeiro do Backoffice (SPEC-FIN-001 §6.6): ajustes com dupla alçada, baixa de débitos, NFS-e e conciliação. */
export function FinanceAdmin() {
  const queryClient = useQueryClient();
  const adjustments = useListAdminFinanceAdjustments(undefined, { query: { retry: false } });
  const debits = useListAdminFinanceDebits({ onlyOpen: true }, { query: { retry: false } });

  const [sellerId, setSellerId] = useState('');
  const [month, setMonth] = useState(currentYearMonth);
  const [kind, setKind] = useState<'credit' | 'debit'>('credit');
  const [appliesToCommission, setAppliesToCommission] = useState(false);
  const [amount, setAmount] = useState('');
  const [reason, setReason] = useState('');
  const [reviewNotes, setReviewNotes] = useState<Record<string, string>>({});
  const [settlementRefs, setSettlementRefs] = useState<Record<string, string>>({});
  const [feedback, setFeedback] = useState<{ ok: boolean; text: string }>();

  const forbidden =
    (adjustments.error instanceof ApiError && adjustments.error.status === 403) ||
    (debits.error instanceof ApiError && debits.error.status === 403);

  if (forbidden) {
    return <Alert severity="warning">{t('finance.admin.noAccess')}</Alert>;
  }

  const adjustmentList = adjustments.data?.status === 200 ? adjustments.data.data : [];
  const debitList = debits.data?.status === 200 ? debits.data.data : [];

  async function refreshAll() {
    await queryClient.invalidateQueries({ queryKey: getListAdminFinanceAdjustmentsQueryKey() });
    await queryClient.invalidateQueries({ queryKey: getListAdminFinanceDebitsQueryKey({ onlyOpen: true }) });
  }

  async function handleRequestAdjustment() {
    setFeedback(undefined);
    try {
      const resp = await requestAdminFinanceAdjustment({
        sellerId: sellerId.trim(),
        kind,
        appliesToCommission,
        amountCents: parseToCents(amount) ?? 0,
        reason: reason.trim(),
        yearMonth: month,
      });
      const dto = resp.data as ManualAdjustmentDto;
      setAmount('');
      setReason('');
      await refreshAll();
      setFeedback({ ok: true, text: t('finance.admin.adjustmentSaved', { status: t(k(`finance.admin.status.${dto.status}`)) }) });
    } catch (e) {
      setFeedback({ ok: false, text: e instanceof ApiError ? e.message : t('common.error') });
    }
  }

  async function handleReview(id: string, approve: boolean) {
    setFeedback(undefined);
    try {
      const note = reviewNotes[id]?.trim() || null;
      const resp = approve ? await approveAdminFinanceAdjustment(id, { note }) : await rejectAdminFinanceAdjustment(id, { note });
      const dto = resp.data as ManualAdjustmentDto;
      await refreshAll();
      setFeedback({ ok: true, text: t('finance.admin.adjustmentSaved', { status: t(k(`finance.admin.status.${dto.status}`)) }) });
    } catch (e) {
      setFeedback({ ok: false, text: e instanceof ApiError ? e.message : t('common.error') });
    }
  }

  async function handleSettle(id: string) {
    setFeedback(undefined);
    try {
      await settleAdminFinanceDebit(id, { reference: (settlementRefs[id] ?? '').trim() });
      await refreshAll();
      setFeedback({ ok: true, text: t('finance.admin.debitSettled') });
    } catch (e) {
      setFeedback({ ok: false, text: e instanceof ApiError ? e.message : t('common.error') });
    }
  }

  async function handleIssueInvoice() {
    setFeedback(undefined);
    try {
      const resp = await issueAdminCommissionInvoice({ sellerId: sellerId.trim(), yearMonth: month });
      const inv = resp.data as CommissionInvoiceDto2;
      setFeedback({
        ok: true,
        text: t('finance.admin.invoiceIssued', {
          number: inv.invoiceNumber,
          code: inv.verificationCode,
          value: formatCents(inv.commissionBaseCents),
        }),
      });
    } catch (e) {
      setFeedback({ ok: false, text: e instanceof ApiError ? e.message : t('common.error') });
    }
  }

  async function handleReconcile() {
    setFeedback(undefined);
    try {
      const resp = await reconcileAdminFinanceMonth({ sellerId: sellerId.trim(), month });
      const rec = resp.data as ReconciliationDto;
      setFeedback({
        ok: rec.isBalanced,
        text: rec.isBalanced
          ? t('finance.admin.reconcileOk', {
              month: rec.yearMonth,
              net: formatCents(rec.ledgerOnlineNetCents),
              commission: formatCents(rec.ledgerCommissionCents),
            })
          : t('finance.admin.reconcileDiff', {
              month: rec.yearMonth,
              deltaNet: formatCents(rec.deltaOnlineNetCents),
              deltaCommission: formatCents(rec.deltaCommissionCents),
            }),
      });
    } catch (e) {
      setFeedback({ ok: false, text: e instanceof ApiError ? e.message : t('common.error') });
    }
  }

  return (
    <Stack spacing={2.5} data-testid="admin-finance">
      <Typography variant="h6" fontWeight={700}>
        {t('finance.admin.title')}
      </Typography>
      {feedback && (
        <Alert severity={feedback.ok ? 'success' : 'error'} data-testid="admin-finance-feedback">
          {feedback.text}
        </Alert>
      )}

      <Card variant="outlined">
        <CardContent>
          <Typography variant="subtitle1" fontWeight={700} gutterBottom>
            {t('finance.admin.invoiceTitle')}
          </Typography>
          <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1.5} alignItems={{ sm: 'center' }} flexWrap="wrap" useFlexGap>
            <TextField
              size="small"
              label={t('finance.admin.sellerId')}
              value={sellerId}
              onChange={(e) => setSellerId(e.target.value)}
              sx={{ minWidth: 280 }}
            />
            <TextField
              size="small"
              type="month"
              label={t('finance.admin.month')}
              value={month}
              onChange={(e) => setMonth(e.target.value)}
              slotProps={{ inputLabel: { shrink: true } }}
            />
            <Button variant="contained" onClick={() => void handleIssueInvoice()} disabled={!sellerId.trim()} data-testid="issue-invoice-btn">
              {t('finance.admin.issueInvoice')}
            </Button>
            <Button variant="outlined" onClick={() => void handleReconcile()} disabled={!sellerId.trim()} data-testid="reconcile-btn">
              {t('finance.admin.reconcile')}
            </Button>
          </Stack>
        </CardContent>
      </Card>

      <Card variant="outlined">
        <CardContent>
          <Typography variant="subtitle1" fontWeight={700}>
            {t('finance.admin.adjustmentsTitle')}
          </Typography>
          <Typography variant="body2" color="text.secondary" sx={{ mb: 1.5 }}>
            {t('finance.admin.adjustmentsHelp')}
          </Typography>
          <Stack spacing={1.5} sx={{ maxWidth: 520, mb: 2 }}>
            <TextField
              select
              size="small"
              label={t('finance.admin.kind')}
              value={kind}
              onChange={(e) => setKind(e.target.value as 'credit' | 'debit')}
            >
              <MenuItem value="credit">{t('finance.admin.credit')}</MenuItem>
              <MenuItem value="debit">{t('finance.admin.debit')}</MenuItem>
            </TextField>
            <TextField size="small" label={t('finance.admin.amount')} value={amount} onChange={(e) => setAmount(e.target.value)} />
            <TextField size="small" label={t('finance.admin.reason')} value={reason} onChange={(e) => setReason(e.target.value)} multiline />
            <FormControlLabel
              control={<Checkbox checked={appliesToCommission} onChange={(e) => setAppliesToCommission(e.target.checked)} />}
              label={t('finance.admin.appliesToCommission')}
            />
            <Button
              variant="contained"
              onClick={() => void handleRequestAdjustment()}
              disabled={!sellerId.trim() || !amount || reason.trim().length < 5}
              sx={{ alignSelf: 'flex-start' }}
              data-testid="request-adjustment-btn"
            >
              {t('finance.admin.requestAdjustment')}
            </Button>
          </Stack>

          <Divider sx={{ my: 1.5 }} />
          {adjustmentList.length === 0 ? (
            <Typography color="text.secondary">{t('finance.admin.adjustmentsEmpty')}</Typography>
          ) : (
            <Stack spacing={1}>
              {adjustmentList.map((adj) => (
                <Card key={adj.id} variant="outlined" data-testid="admin-adjustment">
                  <CardContent sx={{ py: 1.25, '&:last-child': { pb: 1.25 } }}>
                    <Stack direction={{ xs: 'column', sm: 'row' }} justifyContent="space-between" spacing={1}>
                      <Stack spacing={0.25}>
                        <Stack direction="row" spacing={1} alignItems="center">
                          <Chip
                            size="small"
                            color={adj.status === 'approved' ? 'success' : adj.status === 'pending_approval' ? 'warning' : 'default'}
                            label={t(k(`finance.admin.status.${adj.status}`))}
                          />
                          <Typography variant="body2" fontWeight={700}>
                            {adj.kind === 'credit' ? t('finance.admin.credit') : t('finance.admin.debit')} · {formatCents(adj.amountCents)} ({adj.yearMonth})
                          </Typography>
                        </Stack>
                        <Typography variant="body2">{adj.reason}</Typography>
                        <Typography variant="caption" color="text.secondary">
                          {adj.sellerId} · {new Date(adj.requestedAt).toLocaleString('pt-BR')}
                        </Typography>
                      </Stack>
                      {adj.status === 'pending_approval' && (
                        <Stack direction="row" spacing={1} alignItems="center">
                          <TextField
                            size="small"
                            label={t('finance.admin.reviewNote')}
                            value={reviewNotes[adj.id] ?? ''}
                            onChange={(e) => setReviewNotes((prev) => ({ ...prev, [adj.id]: e.target.value }))}
                          />
                          <Button size="small" variant="contained" onClick={() => void handleReview(adj.id, true)}>
                            {t('finance.admin.approve')}
                          </Button>
                          <Button size="small" variant="outlined" color="error" onClick={() => void handleReview(adj.id, false)}>
                            {t('finance.admin.reject')}
                          </Button>
                        </Stack>
                      )}
                    </Stack>
                  </CardContent>
                </Card>
              ))}
            </Stack>
          )}
        </CardContent>
      </Card>

      <Card variant="outlined">
        <CardContent>
          <Typography variant="subtitle1" fontWeight={700} gutterBottom>
            {t('finance.admin.debitsTitle')}
          </Typography>
          {debitList.length === 0 ? (
            <Typography color="text.secondary">{t('finance.admin.debitsEmpty')}</Typography>
          ) : (
            <Stack spacing={1}>
              {debitList.map((debit) => (
                <Card key={debit.id} variant="outlined" data-testid="admin-debit">
                  <CardContent sx={{ py: 1.25, '&:last-child': { pb: 1.25 } }}>
                    <Stack direction={{ xs: 'column', sm: 'row' }} justifyContent="space-between" alignItems={{ sm: 'center' }} spacing={1}>
                      <Typography variant="body2">
                        {t('finance.orderNumber', { number: debit.orderNumber })} · {formatCents(debit.amountCents)} · {debit.sellerId}
                      </Typography>
                      <Stack direction="row" spacing={1} alignItems="center">
                        <TextField
                          size="small"
                          label={t('finance.admin.settlementRef')}
                          value={settlementRefs[debit.id] ?? ''}
                          onChange={(e) => setSettlementRefs((prev) => ({ ...prev, [debit.id]: e.target.value }))}
                        />
                        <Button
                          size="small"
                          variant="contained"
                          disabled={!(settlementRefs[debit.id] ?? '').trim()}
                          onClick={() => void handleSettle(debit.id)}
                        >
                          {t('finance.admin.settleDebit')}
                        </Button>
                      </Stack>
                    </Stack>
                  </CardContent>
                </Card>
              ))}
            </Stack>
          )}
        </CardContent>
      </Card>
    </Stack>
  );
}
