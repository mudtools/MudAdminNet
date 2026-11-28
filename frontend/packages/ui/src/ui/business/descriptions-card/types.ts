import type { DescriptionsProps } from 'antdv-next';

export interface DescriptionsCardProps {
  bordered?: boolean;
  column?: DescriptionsProps['column'];
  description?: string;
  emptyText?: string;
  error?: string;
  items?: NonNullable<DescriptionsProps['items']>;
  loading?: boolean;
  size?: DescriptionsProps['size'];
  title?: string;
}
