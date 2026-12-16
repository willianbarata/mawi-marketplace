import Link from 'next/link';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Container from '@mui/material/Container';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { t } from '@mawi-market/i18n';
import {
  fetchClassifiedsCategories,
  fetchPublicListings,
  PUBLIC_API_URL,
  type PublicCategoryNode,
} from '../../lib/server-api';
import { ClassifiedsSearchClient } from './ClassifiedsSearchClient';

export const dynamic = 'force-dynamic';

function flattenTopCategories(nodes: PublicCategoryNode[]): PublicCategoryNode[] {
  return nodes.filter((n) => !n.prohibited && !n.name.toLowerCase().includes('proibidos'));
}

export default async function ClassifiedsListPage({
  searchParams,
}: {
  searchParams: Promise<{ category?: string }>;
}) {
  const sp = await searchParams;
  const activeCategoryId = sp.category ?? '';
  const [categories, page] = await Promise.all([
    fetchClassifiedsCategories(),
    fetchPublicListings({ categoryId: activeCategoryId || undefined, page: 1, pageSize: 30 }),
  ]);

  const topCategories = flattenTopCategories(categories).map((c) => ({ id: c.id, name: c.name }));

  return (
    <Container maxWidth="md" sx={{ py: { xs: 3, md: 5 } }}>
      <Stack direction={{ xs: 'column', sm: 'row' }} justifyContent="space-between" alignItems={{ sm: 'center' }} spacing={2} sx={{ mb: 3 }}>
        <Box>
          <Typography variant="h4" component="h1" fontWeight={800}>
            {t('classifieds.title')}
          </Typography>
          <Typography color="text.secondary">{t('classifieds.subtitle')}</Typography>
        </Box>
        <Stack direction="row" spacing={1} flexWrap="wrap" useFlexGap>
          <Button
            component={Link}
            href="/desapega/favoritos"
            variant="outlined"
            data-testid="classifieds-favorites-link"
          >
            {t('classifiedsSearch.favoritesNav')}
          </Button>
          <Button
            component={Link}
            href="/desapega/profissional"
            variant="outlined"
            data-testid="classifieds-pro-link"
          >
            {t('ads.proNav')}
          </Button>
          <Button
            component={Link}
            href="/desapega/novo"
            variant="contained"
            data-testid="classifieds-new-btn"
          >
            {t('classifieds.newBtn')}
          </Button>
        </Stack>
      </Stack>

      <ClassifiedsSearchClient
        apiUrl={PUBLIC_API_URL}
        categories={topCategories}
        initialCategoryId={activeCategoryId}
        initialItems={page.items}
      />
    </Container>
  );
}
