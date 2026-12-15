'use client';

import Chip from '@mui/material/Chip';
import Stack from '@mui/material/Stack';
import { useQuery } from '@tanstack/react-query';
import { getCategoryTree, getGetCategoryTreeQueryKey, type CategoryNodeDto } from '@mawi-market/api-client/generated';

/** Categorias da Entrega na home da vertical (SPEC-TAX-001 §6.6). */
export function DeliveryCategories() {
  const params = { vertical: 'delivery' };
  const tree = useQuery({ queryKey: getGetCategoryTreeQueryKey(params), queryFn: async () => (await getCategoryTree(params)).data as CategoryNodeDto[] });
  const leaves = (tree.data ?? []).flatMap((n) => [n, ...(n.children as CategoryNodeDto[])]).filter((n) => n.children.length === 0);
  if (leaves.length === 0) return null;
  return (
    <Stack direction="row" flexWrap="wrap" useFlexGap spacing={1} sx={{ mt: 1 }} data-testid="delivery-categories">
      {leaves.map((n) => (
        <Chip key={n.id} size="small" label={n.name} />
      ))}
    </Stack>
  );
}
