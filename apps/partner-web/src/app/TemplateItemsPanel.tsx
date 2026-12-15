'use client';

import { useState, type FormEvent } from 'react';
import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import Container from '@mui/material/Container';
import List from '@mui/material/List';
import ListItem from '@mui/material/ListItem';
import ListItemText from '@mui/material/ListItemText';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { useQueryClient } from '@tanstack/react-query';
import { ApiError } from '@mawi-market/api-client';
import {
  getListTemplateItemsQueryKey,
  useListTemplateItems,
  useCreateTemplateItem,
} from '@mawi-market/api-client/generated';
import { parseToCents, templateItemSchema } from '@mawi-market/domain-ts';
import { t } from '@mawi-market/i18n';
import { PriceTag } from '@mawi-market/ui';

export function TemplateItemsPanel({ sellerName }: { sellerName: string }) {
  const queryClient = useQueryClient();
  const list = useListTemplateItems();
  const create = useCreateTemplateItem();
  const [name, setName] = useState('');
  const [price, setPrice] = useState('');
  const [errors, setErrors] = useState<Record<string, string>>({});

  async function submit(event: FormEvent) {
    event.preventDefault();
    const parsed = templateItemSchema.safeParse({ name, priceCents: parseToCents(price) ?? -1 });
    if (!parsed.success) {
      setErrors(Object.fromEntries(parsed.error.issues.map((i) => [String(i.path[0]), i.message])));
      return;
    }
    setErrors({});
    try {
      await create.mutateAsync({ data: parsed.data });
      setName('');
      setPrice('');
      await queryClient.invalidateQueries({ queryKey: getListTemplateItemsQueryKey() });
    } catch (error) {
      if (error instanceof ApiError) setErrors({ ...error.fieldErrors, form: error.message });
    }
  }

  const items = list.data?.data.items ?? [];

  return (
    <Container maxWidth="sm" sx={{ py: 2 }}>
      <Typography variant="h4" component="h1" fontWeight={800} gutterBottom>
        {sellerName}
      </Typography>
      <Typography color="text.secondary" gutterBottom>
        {t('template.title')}
      </Typography>
      <Stack component="form" onSubmit={submit} direction={{ xs: 'column', sm: 'row' }} spacing={1.5} sx={{ mb: 3 }}>
        <TextField label={t('template.name')} value={name} onChange={(e) => setName(e.target.value)} error={!!errors.name} helperText={errors.name} fullWidth />
        <TextField label={t('template.price')} value={price} onChange={(e) => setPrice(e.target.value)} error={!!errors.priceCents} helperText={errors.priceCents} inputMode="decimal" />
        <Button type="submit" variant="contained" disabled={create.isPending}>
          {t('template.add')}
        </Button>
      </Stack>
      {errors.form && <Alert severity="error">{errors.form}</Alert>}
      {list.isError && <Alert severity="error">{t('common.error')}</Alert>}
      {list.isSuccess && items.length === 0 && <Typography color="text.secondary">{t('common.empty')}</Typography>}
      <List>
        {items.map((item) => (
          <ListItem key={item.id} divider secondaryAction={<PriceTag cents={item.priceCents} />}>
            <ListItemText primary={item.name} />
          </ListItem>
        ))}
      </List>
    </Container>
  );
}
