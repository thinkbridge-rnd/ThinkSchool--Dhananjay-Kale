import { Quote, filterQuotes } from './quote.model';

const quotes: Quote[] = [
  { id: 1, author: 'Ada Lovelace', text: 'The Analytical Engine weaves algebraic patterns.' },
  { id: 2, author: 'Grace Hopper', text: 'It is easier to ask forgiveness than permission.' },
  { id: 3, author: 'Alan Kay', text: 'The best way to predict the future is to invent it.' },
];

describe('filterQuotes', () => {
  it('returns every quote for a blank or whitespace term', () => {
    expect(filterQuotes(quotes, '')).toEqual(quotes);
    expect(filterQuotes(quotes, '   ')).toEqual(quotes);
  });

  it('matches on author, case-insensitively', () => {
    expect(filterQuotes(quotes, 'grace').map((q) => q.id)).toEqual([2]);
  });

  it('matches on text, case-insensitively', () => {
    expect(filterQuotes(quotes, 'FUTURE').map((q) => q.id)).toEqual([3]);
  });

  it('matches across author and text in one pass', () => {
    // id 1 matches via its text ("algebraic"), id 3 via its author ("Alan Kay")
    expect(filterQuotes(quotes, 'al').map((q) => q.id)).toEqual([1, 3]);
  });

  it('trims the search term', () => {
    expect(filterQuotes(quotes, '  hopper ').map((q) => q.id)).toEqual([2]);
  });

  it('returns an empty list when nothing matches', () => {
    expect(filterQuotes(quotes, 'zzz')).toEqual([]);
  });

  it('handles an empty quote list', () => {
    expect(filterQuotes([], 'anything')).toEqual([]);
    expect(filterQuotes([], '')).toEqual([]);
  });
});
