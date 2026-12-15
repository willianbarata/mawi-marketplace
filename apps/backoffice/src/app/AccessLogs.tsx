'use client';

import { useState, type FormEvent } from 'react';
import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import Stack from '@mui/material/Stack';
import Table from '@mui/material/Table';
import TableBody from '@mui/material/TableBody';
import TableCell from '@mui/material/TableCell';
import TableHead from '@mui/material/TableHead';
import TableRow from '@mui/material/TableRow';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { ApiError } from '@mawi-market/api-client';
import { searchAccessLogs, type AccessLogDto } from '@mawi-market/api-client/generated';
import { t } from '@mawi-market/i18n';

type Found = { items: AccessLogDto[]; totalCount: number };

/** Registros de acesso (SPEC-AUD-001 RN-AUD-04): só com audit.legal; cada consulta entra na trilha. */
export function AccessLogs() {
  const [account, setAccount] = useState('');
  const [from, setFrom] = useState('');
  const [to, setTo] = useState('');
  const [found, setFound] = useState<Found>();
  const [error, setError] = useState<string>();
  const [busy, setBusy] = useState(false);

  async function search(event: FormEvent) {
    event.preventDefault();
    setBusy(true);
    setError(undefined);
    try {
      const response = await searchAccessLogs({
        account: account.trim(),
        from: from ? new Date(`${from}T00:00:00-03:00`).toISOString() : undefined,
        to: to ? new Date(`${to}T23:59:59-03:00`).toISOString() : undefined,
      });
      setFound(response.data as Found);
    } catch (e) {
      setFound(undefined);
      setError(e instanceof ApiError ? (e.status === 403 ? t('audit.accessLogs.noAccess') : e.message) : t('common.error'));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Stack spacing={2}>
      <Alert severity="warning">{t('audit.accessLogs.help')}</Alert>
      <Stack component="form" onSubmit={search} direction={{ xs: 'column', sm: 'row' }} spacing={1}>
        <TextField label={t('audit.accessLogs.account')} value={account} onChange={(e) => setAccount(e.target.value)} size="small" sx={{ flex: 2 }} />
        <TextField label={t('audit.accessLogs.from')} type="date" value={from} onChange={(e) => setFrom(e.target.value)} size="small" slotProps={{ inputLabel: { shrink: true } }} />
        <TextField label={t('audit.accessLogs.to')} type="date" value={to} onChange={(e) => setTo(e.target.value)} size="small" slotProps={{ inputLabel: { shrink: true } }} />
        <Button type="submit" variant="contained" disabled={busy || account.trim().length < 10}>
          {t('audit.accessLogs.search')}
        </Button>
      </Stack>
      {error && <Alert severity="error">{error}</Alert>}
      {found &&
        (found.items.length === 0 ? (
          <Typography color="text.secondary">{t('audit.accessLogs.empty')}</Typography>
        ) : (
          <>
            <Typography color="text.secondary">{t('audit.accessLogs.total', { count: found.totalCount })}</Typography>
            <Table size="small">
              <TableHead>
                <TableRow>
                  <TableCell>{t('audit.accessLogs.when')}</TableCell>
                  <TableCell>{t('audit.accessLogs.ip')}</TableCell>
                  <TableCell>{t('audit.accessLogs.port')}</TableCell>
                  <TableCell>{t('audit.accessLogs.device')}</TableCell>
                  <TableCell>{t('audit.accessLogs.action')}</TableCell>
                </TableRow>
              </TableHead>
              <TableBody>
                {found.items.map((log, i) => (
                  <TableRow key={`${log.occurredAt}-${i}`}>
                    <TableCell>{new Date(log.occurredAt).toLocaleString('pt-BR')}</TableCell>
                    <TableCell>{log.ipAddress ?? '—'}</TableCell>
                    <TableCell>{log.port ?? '—'}</TableCell>
                    <TableCell>{log.deviceId ?? '—'}</TableCell>
                    <TableCell>{log.action}</TableCell>
                  </TableRow>
                ))}
              </TableBody>
            </Table>
          </>
        ))}
    </Stack>
  );
}
