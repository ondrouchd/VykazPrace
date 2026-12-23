import { describe, expect, it } from 'vitest';
import { mergeDescriptionSuggestions } from './descriptionSuggestions';

describe('mergeDescriptionSuggestions', () => {
  it('keeps an exact match entered previously', () => {
    expect(mergeDescriptionSuggestions(
      ['Marketplace'],
      ['Marketplace', 'Marketplace – nastavení'],
      'Marketplace',
    )).toEqual(['Marketplace', 'Marketplace – nastavení']);
  });

  it('uses current overview entries when remote suggestions fail or omit a value', () => {
    expect(mergeDescriptionSuggestions(
      ['Kontrola zařízení'],
      ['Kontrola aktuální', 'Kontrola zařízení', 'Jiná práce'],
      'kontrola',
    )).toEqual(['Kontrola zařízení', 'Kontrola aktuální']);
  });

  it('deduplicates case-insensitively and limits the result', () => {
    expect(mergeDescriptionSuggestions(
      [' Práce A ', 'Práce B'],
      ['práce a', 'PRÁCE C'],
      'práce',
      2,
    )).toEqual(['Práce A', 'Práce B']);
  });
});
