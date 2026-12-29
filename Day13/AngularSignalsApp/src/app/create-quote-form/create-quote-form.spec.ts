import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';

import { AUTH_STORAGE_KEY, AuthService } from '../auth/auth.service';
import { Quote } from '../quotes/quote.model';
import { CreateQuoteForm, MAX_AUTHOR_LENGTH, MAX_TEXT_LENGTH } from './create-quote-form';

describe('CreateQuoteForm', () => {
  let fixture: ComponentFixture<CreateQuoteForm>;
  let el: HTMLElement;
  let http: HttpTestingController;
  let emitted: Quote[];

  const author = () => el.querySelector<HTMLInputElement>('#create-quote-author')!;
  const text = () => el.querySelector<HTMLTextAreaElement>('#create-quote-text')!;
  const button = () => el.querySelector<HTMLButtonElement>('button[type="submit"]')!;
  const content = (selector: string) => el.querySelector(selector)?.textContent?.trim() ?? '';

  async function type(field: HTMLInputElement | HTMLTextAreaElement, value: string): Promise<void> {
    field.value = value;
    field.dispatchEvent(new Event('input'));
    field.dispatchEvent(new Event('blur'));
    await fixture.whenStable();
  }

  async function submit(): Promise<void> {
    button().click();
    await fixture.whenStable();
  }

  async function submitValid(): Promise<void> {
    await type(author(), 'Ada Lovelace');
    await type(text(), 'A quote.');
    await submit();
  }

  beforeEach(async () => {
    sessionStorage.setItem(
      AUTH_STORAGE_KEY,
      JSON.stringify({ accessToken: 'access-1', refreshToken: 'refresh-1' }),
    );
    TestBed.configureTestingModule({
      imports: [CreateQuoteForm],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(CreateQuoteForm);
    el = fixture.nativeElement;
    document.body.appendChild(el); // focus() only works on attached elements
    emitted = [];
    fixture.componentInstance.created.subscribe((quote) => emitted.push(quote));
    await fixture.whenStable();
  });

  afterEach(() => {
    http.verify();
    el.remove();
    sessionStorage.clear();
  });

  describe('when signed out', () => {
    const notice = () => el.querySelector('[data-testid="login-notice"]');

    it('sends the user to the login page instead of posting the quote', async () => {
      const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
      expect(notice()).toBeNull();
      TestBed.inject(AuthService).logout();
      http.expectOne('/api/auth/logout').flush(null);
      await submitValid();

      http.expectNone('/api/quotes');
      expect(navigate).toHaveBeenCalledExactlyOnceWith(['/login'], {
        queryParams: { returnUrl: '/' },
      });
      expect(notice()?.querySelector('a')?.getAttribute('href')).toBe('/login?returnUrl=%2F');
      // Submitting while signed out does not clear the form itself. Navigation is mocked here; opening
      // the login page for real destroys this form, and the draft with it.
      expect(text().value).toBe('A quote.');
    });
  });

  it('labels both fields and shows no errors initially', () => {
    expect(author().labels?.[0].textContent).toBe('Author');
    expect(text().labels?.[0].textContent).toBe('Quote text');
    expect(el.querySelector('.field-error')).toBeNull();
    expect(author().getAttribute('aria-invalid')).toBe('false');
  });

  it('shows linked errors and focuses the first invalid field on an empty submit', async () => {
    await submit();

    expect(content('#create-quote-author-error')).toBe('Author is required.');
    expect(content('#create-quote-text-error')).toBe('Quote text is required.');
    expect(author().getAttribute('aria-invalid')).toBe('true');
    expect(author().getAttribute('aria-describedby')).toContain('create-quote-author-error');
    expect(document.activeElement).toBe(author());
  });

  it('focuses the quote text when only that field is invalid', async () => {
    await type(author(), 'Ada');
    await submit();
    expect(document.activeElement).toBe(text());
  });

  it('renders the error and its description before moving focus to the field', async () => {
    let describedByOnFocus: string | null = null;
    author().addEventListener('focus', () => {
      describedByOnFocus = author().getAttribute('aria-describedby');
    });
    await submit();
    expect(describedByOnFocus).toContain('create-quote-author-error');
  });

  describe('announcing an error on the field that already has focus', () => {
    const announcer = () => el.querySelector<HTMLElement>('[data-testid="field-announcer"]')!;

    // Browsers turn Enter in a text input into a click on the submit button, without moving focus.
    const pressEnter = submit;

    it('announces it once per submit with Enter, because no focus event fires', async () => {
      author().focus();
      let focusEvents = 0;
      author().addEventListener('focus', () => focusEvents++);

      await pressEnter();
      expect(focusEvents).toBe(0);
      expect(document.activeElement).toBe(author());
      expect(announcer().getAttribute('role')).toBe('alert');
      expect(announcer().textContent?.trim()).toBe('Author is required.');

      // A repeated Enter must insert a new node, or the unchanged text would stay silent.
      const firstMessage = announcer().firstElementChild;
      await pressEnter();
      expect(announcer().children.length).toBe(1);
      expect(announcer().firstElementChild).not.toBe(firstMessage);
      expect(announcer().textContent?.trim()).toBe('Author is required.');
    });

    it('stays silent when focus moves, because the focused field is read with its error', async () => {
      await type(author(), 'Ada');
      author().focus();
      await pressEnter();

      expect(document.activeElement).toBe(text());
      expect(announcer().textContent?.trim()).toBe('');
    });

    it('announces a server error for the focused field and clears it on edit', async () => {
      author().focus();
      await submitValid();
      http
        .expectOne('/api/quotes')
        .flush(
          { errors: { Author: ['Author must not contain control characters.'] } },
          { status: 400, statusText: 'Bad Request' },
        );
      await fixture.whenStable();
      expect(announcer().textContent?.trim()).toBe('Author must not contain control characters.');

      author().value = 'Ada';
      author().dispatchEvent(new Event('input', { bubbles: true }));
      await fixture.whenStable();
      expect(announcer().textContent?.trim()).toBe('');
    });
  });

  it('only references existing elements from aria-describedby and label[for]', async () => {
    const expectReferencesToExist = () => {
      for (const field of [author(), text()]) {
        for (const id of field.getAttribute('aria-describedby')!.split(' ')) {
          expect(el.querySelector(`#${id}`), id).not.toBeNull();
        }
      }
      for (const label of Array.from(el.querySelectorAll('label'))) {
        expect(el.querySelector(`#${label.htmlFor}`), label.htmlFor).not.toBeNull();
      }
    };
    expectReferencesToExist();
    await submit();
    expectReferencesToExist();
  });

  it('rejects whitespace-only values without calling the API', async () => {
    await type(author(), ' \t ');
    await type(text(), ' \n\t ');
    await submit();

    http.expectNone('/api/quotes');
    expect(content('#create-quote-author-error')).toBe('Author is required.');
    expect(content('#create-quote-text-error')).toBe('Quote text is required.');
    expect(document.activeElement).toBe(author());
  });

  it('applies the backend rules to normalized values', async () => {
    await type(author(), '   ');
    expect(content('#create-quote-author-error')).toBe('Author is required.');

    await type(author(), '...');
    expect(content('#create-quote-author-error')).toContain('at least one letter or digit');

    await type(author(), 'a'.repeat(MAX_AUTHOR_LENGTH + 1));
    expect(content('#create-quote-author-error')).toContain('200 characters or fewer');

    await type(author(), `  ${'a'.repeat(MAX_AUTHOR_LENGTH)}  `);
    expect(content('#create-quote-author-error')).toBe('');

    await type(text(), 'a'.repeat(MAX_TEXT_LENGTH + 1));
    expect(content('#create-quote-text-error')).toContain('1000 characters or fewer');
    expect(text().getAttribute('aria-invalid')).toBe('true');

    await type(text(), ` ${'a'.repeat(MAX_TEXT_LENGTH)}\n`);
    expect(content('#create-quote-text-error')).toBe('');
    expect(text().getAttribute('aria-invalid')).toBe('false');
  });

  it('posts normalized values once, then resets, announces and emits the quote', async () => {
    await type(author(), '  Ada   Lovelace ');
    await type(text(), ' A quote. ');
    await submit();

    expect(button().getAttribute('aria-disabled')).toBe('true');
    expect(button().textContent).toContain('Creating…');
    await submit(); // ignored while saving; expectOne below proves it

    const request = http.expectOne('/api/quotes');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({ author: 'Ada Lovelace', text: 'A quote.' });

    const saved: Quote = { id: 9, author: 'Ada Lovelace', text: 'A quote.' };
    request.flush(saved, { status: 201, statusText: 'Created' });
    await fixture.whenStable();

    expect(emitted).toEqual([saved]);
    expect(author().value).toBe('');
    expect(el.querySelector('.field-error')).toBeNull();
    expect(content('[role="status"]')).toBe('Quote #9 by Ada Lovelace was created.');
    expect(button().getAttribute('aria-disabled')).toBe('false');
  });

  describe('after a quote is created while a field keeps focus', () => {
    const fields = { author, text };

    async function createFrom(field: HTMLInputElement | HTMLTextAreaElement): Promise<void> {
      await type(author(), 'Ada Lovelace');
      await type(text(), 'A quote.');
      field.focus();
      await submit();
      http
        .expectOne('/api/quotes')
        .flush(
          { id: 9, author: 'Ada Lovelace', text: 'A quote.' },
          { status: 201, statusText: 'Created' },
        );
      await fixture.whenStable();
      expect(document.activeElement).toBe(field);
    }

    it.each(['text', 'author'] as const)(
      'shows no false required error when the reset %s field loses focus',
      async (name) => {
        const field = fields[name]();
        await createFrom(field);
        expect(author().value).toBe('');
        expect(text().value).toBe('');
        expect(content('[role="status"]')).toBe('Quote #9 by Ada Lovelace was created.');

        field.blur();
        await fixture.whenStable();

        expect(el.querySelector('.field-error')).toBeNull();
        expect(author().getAttribute('aria-invalid')).toBe('false');
        expect(text().getAttribute('aria-invalid')).toBe('false');
        expect(content('[role="status"]')).toBe('Quote #9 by Ada Lovelace was created.');
      },
    );

    it('still validates the next draft on blur and on submit', async () => {
      await createFrom(text());
      await type(text(), 'Next');
      await type(text(), '');
      expect(content('#create-quote-text-error')).toBe('Quote text is required.');
      expect(content('#create-quote-author-error')).toBe('');

      await submit();
      expect(content('#create-quote-author-error')).toBe('Author is required.');
      expect(document.activeElement).toBe(author());
    });
  });

  it('does not blur the edited field on mousedown, so a new error cannot move the button mid-click', async () => {
    await type(author(), 'Ada');
    text().focus();

    // A browser moves focus on mousedown unless it is cancelled. The blur would render the field
    // error, push the button down before mouseup, and the browser would then drop the click.
    const mousedown = new MouseEvent('mousedown', { bubbles: true, cancelable: true });
    button().dispatchEvent(mousedown);
    await fixture.whenStable();
    expect(mousedown.defaultPrevented).toBe(true);
    expect(el.querySelector('.field-error')).toBeNull();

    await submit();
    expect(content('#create-quote-text-error')).toBe('Quote text is required.');
    expect(document.activeElement).toBe(text());
  });

  it('announces the submitting state in the status region until the request finishes', async () => {
    const status = () => el.querySelector<HTMLElement>('[role="status"]')!;
    const region = status();
    await submitValid();
    expect(status()).toBe(region); // same node, or screen readers would not announce the change
    expect(status().textContent?.trim()).toBe('Creating quote…');
    expect(status().classList).toContain('visually-hidden'); // the button shows it visually

    http.expectOne('/api/quotes').flush(null, { status: 500, statusText: 'Error' });
    await fixture.whenStable();
    expect(status().textContent).toBe(''); // not even whitespace: the CSS relies on :empty
    expect(status().classList).not.toContain('visually-hidden');
  });

  it('shows server field errors beside the field until it is edited', async () => {
    await submitValid();
    http
      .expectOne('/api/quotes')
      .flush(
        { errors: { Text: ['Text must not contain control characters.'] } },
        { status: 400, statusText: 'Bad Request' },
      );
    await fixture.whenStable();

    expect(content('#create-quote-text-error')).toBe('Text must not contain control characters.');
    expect(document.activeElement).toBe(text());

    await type(text(), 'Another quote.');
    expect(content('#create-quote-text-error')).toBe('');
  });

  it('explains a network failure and allows a retry', async () => {
    await submitValid();
    http.expectOne('/api/quotes').error(new ProgressEvent('error'));
    await fixture.whenStable();

    expect(content('[role="alert"]')).toBe(
      'Could not reach the Quotes API. Your quote was not saved.',
    );
    expect(text().value).toBe('A quote.');

    await submit();
    expect(content('[role="alert"]')).toBe('');
    http.expectOne('/api/quotes').flush({ id: 1, author: 'Ada Lovelace', text: 'A quote.' });
  });

  it.each([
    [401, 'You need to sign in before you can create a quote.'],
    [403, 'Your account is not allowed to create quotes.'],
    [500, 'Could not create the quote. The Quotes API returned 500.'],
  ])('keeps the input and explains HTTP %i', async (status, message) => {
    await submitValid();
    http.expectOne('/api/quotes').flush(null, { status, statusText: 'Error' });
    await fixture.whenStable();

    expect(content('[role="alert"]')).toBe(message);
    expect(author().value).toBe('Ada Lovelace');
    expect(emitted).toEqual([]);
  });
});
