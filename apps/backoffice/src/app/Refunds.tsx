'use client';

import { useState } from 'react';
import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { ApiError } from '@mawi-market/api-client';
import { refundOrder, type PaymentDto } from '@mawi-market/api-client/generated';
import { formatCents, parseToCents } from '@mawi-market/domain-ts';
import { t } from '@mawi-market/i18n';

/** Estorno manual do operador (SPEC-PAY-001 §6.7, permissão payments.refund), sempre auditado. */
export function Refunds() {
  const [orderId, setOrderId] = useState('');
  const [amount, setAmount] = useState('');
  const [reason, setReason] = useState('');
  const [result, setResult] = useState<{ ok: boolean; text: string }>();

  async function submit() {
    setResult(undefined);
    try {
      const response = await refundOrder(orderId.trim(), { amountCents: parseToCents(amount) ?? 0, reason });
      const payment = response.data as PaymentDto;
      setResult({ ok: true, text: t('refunds.done', { value: formatCents(payment.refundedCents) }) });
    } catch (e) {
      setResult({ ok: false, text: e instanceof ApiError ? e.message : t('common.error') });
    }
  }

  return (
    <Stack spacing={2} sx={{ maxWidth: 480 }}>
      <Typography variant="h6">{t('refunds.title')}</Typography>
      <TextField label={t('refunds.orderId')} value={orderId} onChange={(e) => setOrderId(e.target.value)} size="small" />
      <TextField label={t('refunds.amount')} value={amount} onChange={(e) => setAmount(e.target.value)} size="small" />
      <TextField label={t('refunds.reason')} value={reason} onChange={(e) => setReason(e.target.value)} size="small" multiline />
      <Button variant="contained" onClick={() => void submit()} disabled={!orderId.trim() || !amount || !reason.trim()} sx={{ alignSelf: 'flex-start' }}>
        {t('refunds.submit')}
      </Button>
      {result && <Alert severity={result.ok ? 'success' : 'error'}>{result.text}</Alert>}
    </Stack>
  );
}
