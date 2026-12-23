function normalizedDescription(value: string): string {
  return value.trim().toLocaleLowerCase('cs-CZ');
}

export function mergeDescriptionSuggestions(
  remote: string[],
  fallback: string[],
  query: string,
  limit = 10,
): string[] {
  const normalizedQuery = normalizedDescription(query);
  const suggestions: string[] = [];
  const seen = new Set<string>();

  for (const value of [...remote, ...fallback]) {
    const description = value.trim();
    const normalized = normalizedDescription(description);
    if (!normalized || seen.has(normalized) ||
      normalizedQuery && !normalized.includes(normalizedQuery)) continue;

    seen.add(normalized);
    suggestions.push(description);
    if (suggestions.length >= limit) break;
  }

  return suggestions;
}
