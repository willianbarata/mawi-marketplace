'use client';

import { useState } from 'react';
import Link from 'next/link';
import { useRouter } from 'next/navigation';
import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import Stack from '@mui/material/Stack';
import { ApiError } from '@mawi-market/api-client';
import { useOpenConversation } from '@mawi-market/api-client/generated';
import { t } from '@mawi-market/i18n';
import { useWebSession } from '../../WebSession';

export function StartChatButton({ listingId, slug }: { listingId: string; slug: string }) {
  const router = useRouter();
  const { status } = useWebSession();
  const openMut = useOpenConversation();
  const [error, setError] = useState<string | null>(null);

  if (status === 'loading') return null;

  if (status !== 'signedIn') {
    return (
      <Button
        component={Link}
        href={`/entrar?next=${encodeURIComponent(`/desapega/${slug}`)}`}
        variant="contained"
        data-testid="start-chat-login-btn"
      >
        {t('chat.startBtn')}
      </Button>
    );
  }

  const handleStart = async () => {
    setError(null);
    try {
      const res = await openMut.mutateAsync({ data: { listingId, initialMessage: null } });
      if (res.status === 201) {
        router.push(`/mensagens/${res.data.id}`);
      }
    } catch (err) {
      setError(err instanceof ApiError ? err.message : String(err));
    }
  };

  return (
    <Stack spacing={1}>
      {error && <Alert severity="error">{error}</Alert>}
      <Button
        variant="contained"
        disabled={openMut.isPending}
        onClick={() => void handleStart()}
        data-testid="start-chat-btn"
      >
        {t('chat.startBtn')}
      </Button>
    </Stack>
  );
}
