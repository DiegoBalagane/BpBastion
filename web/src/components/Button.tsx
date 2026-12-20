import type { ButtonHTMLAttributes } from 'react';
import styles from './Button.module.css';

interface Props extends ButtonHTMLAttributes<HTMLButtonElement> {
  variant?: 'primary' | 'secondary';
  block?: boolean;
}

export function Button({ variant = 'primary', block = false, className, type = 'button', ...rest }: Props) {
  const cls = [styles.button, styles[variant], block ? styles.block : '', className ?? ''].join(' ').trim();
  return <button type={type} className={cls} {...rest} />;
}
