import { z } from 'zod';

/** Formulário do item de exemplo (espelha as regras do TemplateItem no backend). */
export const templateItemSchema = z.object({
  name: z.string().trim().min(1, 'Informe o nome.').max(120, 'Use até 120 caracteres.'),
  priceCents: z.number().int().min(0, 'O preço não pode ser negativo.'),
});

export type TemplateItemForm = z.infer<typeof templateItemSchema>;
