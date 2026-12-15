'use client';

import { useState } from 'react';
import Alert from '@mui/material/Alert';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Card from '@mui/material/Card';
import CardContent from '@mui/material/CardContent';
import Chip from '@mui/material/Chip';
import Divider from '@mui/material/Divider';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { ApiError, downloadBlob } from '@mawi-market/api-client';
import {
  exportSellerFinanceCsv,
  useGetSellerFinanceStatement,
  useListSellerFinanceInvoices,
  type CommissionInvoiceDto2,
  type SellerStatementDto,
} from '@mawi-market/api-client/generated';
import { formatCents } from '@mawi-market/domain-ts';
import { t, type MessageKey } from '@mawi-market/i18n';

const k = (key: string) => key as MessageKey;

function currentYearMonth(): string {
  const now = new Date();
  const y = now.getFullYear();
  const m = String(now.getMonth() + 1).padStart(2, '0');
  return `${y}-${m}`;
}

/** Aba Financeiro da loja no Portal do Parceiro (SPEC-FIN-001 §6.6). Acesso: dono e financeiro. */
export function FinanceTab() {
  const [month, setMonth] = useState(currentYearMonth);
  const [csvBusy, setCsvBusy] = useState(false);
  const [csvError, setCsvError] = useState<string>();

  const statement = useGetSellerFinanceStatement({ month }, { query: { retry: false } });
  const invoices = useListSellerFinanceInvoices({ query: { retry: false } });

  const data = statement.data?.status === 200 ? (statement.data.data as SellerStatementDto) : undefined;
  const invoiceList = invoices.data?.status === 200 ? (invoices.data.data as CommissionInvoiceDto2[]) : [];

  async function handleDownloadCsv() {
    setCsvBusy(true);
    setCsvError(undefined);
    try {
      const resp = await exportSellerFinanceCsv({ month });
      const blob = resp.data instanceof Blob ? resp.data : new Blob([String(resp.data ?? '')], { type: 'text/csv;charset=utf-8' });
      downloadBlob(blob, `extrato-mawi-${month}.csv`);
    } catch (e) {
      setCsvError(e instanceof ApiError ? e.message : t('common.error'));
    } finally {
      setCsvBusy(false);
    }
  }

  return (
    <Stack spacing={2} data-testid="finance-tab">
      <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1.5} alignItems={{ sm: 'center' }} justifyContent="space-between">
        <Typography variant="h6" fontWeight={700}>
          {t('finance.title')}
        </Typography>
        <Stack direction="row" spacing={1} alignItems="center">
          <TextField
            size="small"
            type="month"
            label={t('finance.month')}
            value={month}
            onChange={(e) => setMonth(e.target.value)}
            slotProps={{ inputLabel: { shrink: true } }}
          />
          <Button variant="outlined" onClick={() => void handleDownloadCsv()} disabled={csvBusy || !month} data-testid="download-finance-csv">
            {t('finance.downloadCsv')}
          </Button>
        </Stack>
      </Stack>

      {csvError && <Alert severity="error">{csvError}</Alert>}
      {statement.isLoading && <Typography color="text.secondary">{t('common.loading')}</Typography>}
      {statement.error instanceof ApiError && <Alert severity="error">{statement.error.message}</Alert>}

      {data && (
        <>
          <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr 1fr', sm: 'repeat(4, 1fr)' }, gap: 1.5 }} data-testid="finance-summary">
            <MetricCard label={t('finance.gross')} value={formatCents(data.summary.grossCents)} />
            <MetricCard label={t('finance.commission')} value={formatCents(data.summary.commissionCents)} />
            <MetricCard label={t('finance.onlineNet')} value={formatCents(data.summary.onlineNetCents)} />
            <MetricCard label={t('finance.net')} value={formatCents(data.summary.netCents)} highlight />
            <MetricCard label={t('finance.refunded')} value={formatCents(data.summary.refundedGrossCents)} />
            <MetricCard label={t('finance.processingFee')} value={formatCents(data.summary.processingFeeCents)} />
            <MetricCard label={t('finance.adjustments')} value={formatCents(data.summary.adjustmentsNetCents)} />
            <MetricCard label={t('finance.openDebits')} value={formatCents(data.summary.openDebitCents)} />
          </Box>

          {data.invoice && (
            <Alert severity="info" data-testid="month-invoice-alert">
              {t('finance.invoiceMonthIssued', {
                number: data.invoice.invoiceNumber,
                code: data.invoice.verificationCode,
                value: formatCents(data.invoice.commissionBaseCents),
              })}
            </Alert>
          )}

          {data.openDebits.length > 0 && (
            <Card variant="outlined">
              <CardContent>
                <Typography variant="subtitle1" fontWeight={700} gutterBottom>
                  {t('finance.openDebitsTitle')}
                </Typography>
                <Stack spacing={0.75}>
                  {data.openDebits.map((debit) => (
                    <Stack key={debit.id} direction="row" justifyContent="space-between" alignItems="center" data-testid="seller-open-debit">
                      <Typography variant="body2">
                        {t('finance.orderNumber', { number: debit.orderNumber })} · {new Date(debit.recordedAt).toLocaleString('pt-BR')}
                      </Typography>
                      <Chip size="small" color="warning" label={formatCents(debit.amountCents)} />
                    </Stack>
                  ))}
                </Stack>
              </CardContent>
            </Card>
          )}

          <Divider />
          <Typography variant="subtitle1" fontWeight={700}>
            {t('finance.entriesTitle')}
          </Typography>
          {data.entries.length === 0 && <Typography color="text.secondary">{t('finance.empty')}</Typography>}
          <Stack spacing={1}>
            {data.entries.map((entry) => (
              <Card key={entry.id} variant="outlined" data-testid="finance-entry">
                <CardContent sx={{ py: 1.25, '&:last-child': { pb: 1.25 } }}>
                  <Stack direction={{ xs: 'column', sm: 'row' }} justifyContent="space-between" spacing={1}>
                    <Stack spacing={0.25}>
                      <Stack direction="row" spacing={1} alignItems="center" flexWrap="wrap">
                        <Chip size="small" label={t(k(`finance.kinds.${entry.kind}`))} />
                        <Typography variant="body2" fontWeight={600}>
                          {entry.description}
                        </Typography>
                      </Stack>
                      <Typography variant="caption" color="text.secondary">
                        {new Date(entry.occurredAt).toLocaleString('pt-BR')}
                        {entry.paymentMethod ? ` · ${entry.paymentMethod}` : ''}
                      </Typography>
                    </Stack>
                    <Stack direction="row" spacing={2} alignItems="center" flexWrap="wrap">
                      <Typography variant="body2" color="text.secondary">
                        {t('finance.gross')}: {formatCents(entry.grossCents)}
                      </Typography>
                      <Typography variant="body2" color="text.secondary">
                        {t('finance.commission')}: {formatCents(entry.commissionCents)}
                      </Typography>
                      <Typography variant="body2" fontWeight={700}>
                        {t('finance.net')}: {formatCents(entry.netCents)}
                      </Typography>
                    </Stack>
                  </Stack>
                </CardContent>
              </Card>
            ))}
          </Stack>
        </>
      )}

      <Divider />
      <Typography variant="subtitle1" fontWeight={700}>
        {t('finance.invoicesTitle')}
      </Typography>
      {invoiceList.length === 0 ? (
        <Typography color="text.secondary">{t('finance.invoicesEmpty')}</Typography>
      ) : (
        <Stack spacing={0.75} data-testid="seller-invoices">
          {invoiceList.map((inv) => (
            <Typography key={inv.id} variant="body2">
              {t('finance.invoiceLine', {
                month: inv.yearMonth,
                number: inv.invoiceNumber,
                code: inv.verificationCode,
                value: formatCents(inv.commissionBaseCents),
                provider: inv.provider,
              })}
            </Typography>
          ))}
        </Stack>
      )}
    </Stack>
  );
}

function MetricCard({ label, value, highlight }: { label: string; value: string; highlight?: boolean }) {
  return (
    <Card variant="outlined">
      <CardContent sx={{ py: 1.25, '&:last-child': { pb: 1.25 } }}>
        <Typography variant="caption" color="text.secondary">
          {label}
        </Typography>
        <Typography variant="subtitle1" fontWeight={highlight ? 800 : 700}>
          {value}
        </Typography>
      </CardContent>
    </Card>
  );
}
