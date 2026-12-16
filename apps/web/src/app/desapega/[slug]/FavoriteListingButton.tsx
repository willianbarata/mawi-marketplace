'use client';

import Link from 'next/link';
import Button from '@mui/material/Button';
import {
  useAddListingFavorite,
  useListMyFavoriteListings,
  useRemoveListingFavorite,
} from '@mawi-market/api-client/generated';
import { t } from '@mawi-market/i18n';
import { useWebSession } from '../../WebSession';

export function FavoriteListingButton({ listingId, slug }: { listingId: string; slug: string }) {
  const { status } = useWebSession();
  const favsQuery = useListMyFavoriteListings({ query: { enabled: status === 'signedIn' } });
  const addMut = useAddListingFavorite();
  const removeMut = useRemoveListingFavorite();

  if (status === 'loading') return null;

  if (status !== 'signedIn') {
    return (
      <Button
        component={Link}
        href={`/entrar?next=${encodeURIComponent(`/desapega/${slug}`)}`}
        variant="outlined"
        data-testid="favorite-login-btn"
      >
        {t('classifiedsSearch.favoriteAdd')}
      </Button>
    );
  }

  const favs = favsQuery.data?.status === 200 ? favsQuery.data.data : [];
  const isFav = favs.some((f) => f.id === listingId);
  const busy = addMut.isPending || removeMut.isPending;

  const toggle = async () => {
    if (isFav) {
      await removeMut.mutateAsync({ listingId });
    } else {
      await addMut.mutateAsync({ listingId });
    }
    await favsQuery.refetch();
  };

  return (
    <Button
      variant={isFav ? 'contained' : 'outlined'}
      color={isFav ? 'secondary' : 'primary'}
      disabled={busy}
      onClick={() => void toggle()}
      data-testid="favorite-listing-btn"
    >
      {isFav ? t('classifiedsSearch.favoriteRemove') : t('classifiedsSearch.favoriteAdd')}
    </Button>
  );
}
