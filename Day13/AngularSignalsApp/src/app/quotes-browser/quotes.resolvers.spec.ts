import { parsePositiveInt } from './quotes.resolvers';

describe('parsePositiveInt', () => {
  it.each([
    ['1', 1],
    ['2147483647', 2147483647],
  ])('accepts "%s"', (value, expected) => expect(parsePositiveInt(value)).toBe(expected));

  it.each([null, '', 'abc', '0', '-1', '1.5', '1e3', ' 1', '12abc', '2147483648'])(
    'rejects %j',
    (value) => expect(parsePositiveInt(value)).toBeNull(),
  );
});
