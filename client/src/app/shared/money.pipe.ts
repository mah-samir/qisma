import { Pipe, PipeTransform } from '@angular/core';
import { formatMoney } from '../core/money';

@Pipe({ name: 'money' })
export class MoneyPipe implements PipeTransform {
  transform(minor: number | null | undefined, currency: string, signed = false): string {
    if (minor == null) return '';
    const text = formatMoney(Math.abs(minor), currency);
    if (!signed || minor === 0) return minor < 0 ? `−${text}` : text;
    return minor > 0 ? `+${text}` : `−${text}`;
  }
}
