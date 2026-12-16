'use client';

import { useState } from 'react';
import Link from 'next/link';
import Alert from '@mui/material/Alert';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import MenuItem from '@mui/material/MenuItem';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { ApiError } from '@mawi-market/api-client';
import { useCreateTrustReport } from '@mawi-market/api-client/generated';
import { t, type MessageKey } from '@mawi-market/i18n';
import { useWebSession } from '../../WebSession';

const REASONS = ['prohibited_item', 'scam', 'counterfeit', 'wrong_category', 'offensive', 'duplicate', 'other'] as const;

export function ReportListingBox({ listingId, slug }: { listingId: string; slug: string }) {
  const { status } = useWebSession();
  const [open, setOpen] = useState(false);
  const [reason, setReason] = useState<string>('scam');
  const [details, setDetails] = useState('');
  const [message, setMessage] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const reportMut = useCreateTrustReport();

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setError(null);
    setMessage(null);
    try {
      const res = await reportMut.mutateAsync({
        data: {
          targetType: 'listing',
          targetId: listingId,
          reason,
          details: details.trim() || null,
        },
      });
      if (res.status === 201) {
        setMessage(res.data.autoUnpublished ? t('trust.report.sentUnpublished') : t('trust.report.sent'));
        setOpen(false);
        setDetails('');
      }
    } catch (err) {
      setError(err instanceof ApiError ? err.message : String(err));
    }
  };

  return (
    <Box data-testid="report-listing-box">
      {message && (
        <Alert severity="success" sx={{ mb: 1.5 }} data-testid="report-listing-success">
          {message}
        </Alert>
      )}
      {error && (
        <Alert severity="error" sx={{ mb: 1.5 }} data-testid="report-listing-error">
          {error}
        </Alert>
      )}
      {!open ? (
        <Button size="small" color="error" variant="text" onClick={() => setOpen(true)} data-testid="report-listing-open-btn">
          {t('trust.report.btn')}
        </Button>
      ) : status !== 'signedIn' ? (
        <Stack spacing={1}>
          <Typography variant="body2" color="text.secondary">
            {t('trust.report.loginRequired')}
          </Typography>
          <Button component={Link} href={`/entrar?next=${encodeURIComponent(`/desapega/${slug}`)}`} size="small" variant="outlined">
            {t('web.nav.signIn')}
          </Button>
        </Stack>
      ) : (
        <Box component="form" onSubmit={handleSubmit}>
          <Stack spacing={1.5}>
            <Typography variant="subtitle2" fontWeight={700}>
              {t('trust.report.title')}
            </Typography>
            <TextField
              select
              size="small"
              label={t('trust.report.reason')}
              value={reason}
              onChange={(e) => setReason(e.target.value)}
              inputProps={{ 'data-testid': 'report-reason-select' }}
            >
              {REASONS.map((r) => (
                <MenuItem key={r} value={r}>
                  {t(`trust.report.reasons.${r}` as MessageKey)}
                </MenuItem>
              ))}
            </TextField>
            <TextField
              size="small"
              multiline
              minRows={2}
              label={t('trust.report.details')}
              value={details}
              onChange={(e) => setDetails(e.target.value)}
              inputProps={{ 'data-testid': 'report-details-input' }}
            />
            <Stack direction="row" spacing={1}>
              <Button type="submit" size="small" variant="contained" color="error" disabled={reportMut.isPending} data-testid="report-submit-btn">
                {t('trust.report.submit')}
              </Button>
              <Button size="small" onClick={() => setOpen(false)}>
                {t('trust.cancel')}
              </Button>
            </Stack>
          </Stack>
        </Box>
      )}
    </Box>
  );
}
