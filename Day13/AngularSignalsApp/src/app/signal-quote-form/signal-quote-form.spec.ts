import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { throwError } from 'rxjs';

import { routes } from '../app.routes';
import { AUTH_STORAGE_KEY } from '../auth/auth.service';
import { MAX_AUTHOR_LENGTH, MAX_TEXT_LENGTH } from '../create-quote-form/create-quote-form';
import { QuotesApiService } from '../quotes/quotes-api.service';
import { QuotesDashboard } from '../quotes-dashboard/quotes-dashboard';
import { SignalQuoteForm } from './signal-quote-form';

describe('SignalQuoteForm', () => {
  let fixture: ComponentFixture<SignalQuoteForm>;
  let component: SignalQuoteForm;
  let el: HTMLElement;
  let http: HttpTestingController;

  const author = () => el.querySelector<HTMLInputElement>('#signal-quote-author')!;
  const text = () => el.querySelector<HTMLTextAreaElement>('#signal-quote-text')!;
  const button = () => el.querySelector<HTMLButtonElement>('button[type="submit"]')!;
  const content = (selector: string) => el.querySelector(selector)?.textContent?.trim() ?? '';
  const authorError = () => content('#signal-quote-author-error');
  const textError = () => content('#signal-quote-text-error');
  const submitError = () => content('[data-testid="submit-error"]');
  const announcement = () => content('[data-testid="field-announcer"]');
  const shownState = (field: 'author' | 'text') =>
    Array.from(el.querySelectorAll(`[data-testid="state-${field}"] td`), (td) => td.textContent);

  async function input(field: HTMLInputElement | HTMLTextAreaElement, value: string) {
    field.value = value;
    field.dispatchEvent(new Event('input', { bubbles: true }));
    await fixture.whenStable();
  }

  async function type(field: HTMLInputElement | HTMLTextAreaElement, value: string) {
    await input(field, value);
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

  /**
   * Submission is Promise-based, and `whenStable()` alone can resolve before it has finished.
   * The Reactive Forms version does not need this: it updates synchronously in `subscribe()`.
   */
  async function submissionToFinish(): Promise<void> {
    await vi.waitUntil(() => !component.quoteForm().submitting());
    await fixture.whenStable();
  }

  async function respond(status: number, body: object | null = null): Promise<void> {
    http.expectOne('/api/quotes').flush(body, { status, statusText: 'Status' });
    await submissionToFinish();
  }

  beforeEach(async () => {
    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(SignalQuoteForm);
    component = fixture.componentInstance;
    el = fixture.nativeElement;
    document.body.appendChild(el); // focus() only works on attached elements
    await fixture.whenStable();
  });

  afterEach(() => {
    http.verify();
    el.remove();
  });

  describe('field states', () => {
    it('starts pristine, untouched and without visible errors', () => {
      expect(component.model()).toEqual({ author: '', text: '' });
      expect(component.quoteForm().dirty()).toBe(false);
      expect(component.quoteForm().touched()).toBe(false);
      expect(shownState('author')).toEqual(['Pristine', 'Untouched', 'Invalid']);
      expect(el.querySelector('.field-error')).toBeNull();
      expect(author().getAttribute('aria-invalid')).toBe('false');
    });

    it('becomes dirty on input and touched only on blur', async () => {
      await input(author(), 'Ada');
      expect(component.model().author).toBe('Ada');
      expect(shownState('author')).toEqual(['Dirty', 'Untouched', 'Valid']);
      expect(shownState('text')).toEqual(['Pristine', 'Untouched', 'Invalid']);

      author().dispatchEvent(new Event('blur'));
      await fixture.whenStable();
      expect(shownState('author')).toEqual(['Dirty', 'Touched', 'Valid']);
    });

    it('hides an error until the field has been visited', async () => {
      await input(author(), '...');
      expect(authorError()).toBe('');
      author().dispatchEvent(new Event('blur'));
      await fixture.whenStable();
      expect(authorError()).toBe('Author must contain at least one letter or digit.');
    });
  });

  describe('validation', () => {
    it('touches every field, links the errors and focuses the first one on an empty submit', async () => {
      let describedByOnFocus: string | null = null;
      author().addEventListener('focus', () => {
        describedByOnFocus = author().getAttribute('aria-describedby');
      });
      await submit();

      expect(component.quoteForm.author().touched()).toBe(true);
      expect(component.quoteForm.text().touched()).toBe(true);
      expect(authorError()).toBe('Author is required.');
      expect(textError()).toBe('Quote text is required.');
      expect(author().getAttribute('aria-invalid')).toBe('true');
      expect(document.activeElement).toBe(author());
      // The error was already rendered and linked when focus arrived.
      expect(describedByOnFocus).toContain('signal-quote-author-error');
      for (const field of [author(), text()]) {
        expect(field.required).toBe(true);
        expect(el.querySelector(`label[for="${field.id}"]`)).not.toBeNull();
        for (const id of field.getAttribute('aria-describedby')!.split(' ')) {
          expect(el.querySelector(`#${id}`), id).not.toBeNull();
        }
      }
    });

    it('focuses the quote text when only that field is invalid', async () => {
      await type(author(), 'Ada');
      await submit();
      expect(document.activeElement).toBe(text());
      expect(announcement()).toBe(''); // read with the newly focused field instead
    });

    it('keeps focus in the field on mousedown, so a new error cannot move the button', () => {
      const mousedown = new MouseEvent('mousedown', { bubbles: true, cancelable: true });
      button().dispatchEvent(mousedown);
      expect(mousedown.defaultPrevented).toBe(true);
    });

    it('announces the error on each submit when focus is already on the field', async () => {
      author().focus();
      await submit();
      expect(announcement()).toBe('Author is required.');

      // A new node, or screen readers would not announce the unchanged text again.
      const first = el.querySelector('[data-testid="field-announcer"] span');
      await submit();
      expect(announcement()).toBe('Author is required.');
      expect(el.querySelector('[data-testid="field-announcer"] span')).not.toBe(first);

      await input(author(), 'Ada');
      expect(announcement()).toBe('');
    });

    it('rejects whitespace-only values without calling the API', async () => {
      await type(author(), ' \t ');
      await type(text(), ' \n\t ');
      await submit();

      http.expectNone('/api/quotes');
      expect(authorError()).toBe('Author is required.');
      expect(textError()).toBe('Quote text is required.');
    });

    it('applies the maximum lengths to normalized values', async () => {
      await type(author(), 'a'.repeat(MAX_AUTHOR_LENGTH + 1));
      expect(authorError()).toBe('Author must be 200 characters or fewer.');
      await type(author(), `  ${'a'.repeat(MAX_AUTHOR_LENGTH)}  `);
      expect(authorError()).toBe('');

      await type(text(), 'a'.repeat(MAX_TEXT_LENGTH + 1));
      expect(textError()).toBe('Quote text must be 1000 characters or fewer.');
      await type(text(), ` ${'a'.repeat(MAX_TEXT_LENGTH)}\n`);
      expect(textError()).toBe('');
    });

    it('does not set maxlength, with which browsers silently cut off pasted text', () => {
      expect(author().hasAttribute('maxlength')).toBe(false);
      expect(text().hasAttribute('maxlength')).toBe(false);
    });

    it.each(['...', '\u200B', '🎉'])('rejects %j, which has no letter or digit', async (value) => {
      await type(author(), value);
      await type(text(), value);
      expect(authorError()).toBe('Author must contain at least one letter or digit.');
      expect(textError()).toBe('Quote text must contain at least one letter or digit.');
    });

    it.each(['é', '李', '٣', '𐐀'])('accepts the Unicode letter or digit %j', async (value) => {
      await type(author(), value);
      await type(text(), value);
      expect(component.quoteForm().valid()).toBe(true);
    });
  });

  describe('submission', () => {
    it('posts the normalized values once, then resets and announces the quote', async () => {
      await type(author(), '  Ada \t Lovelace ');
      await type(text(), ' A  quote. ');
      await submit();

      expect(component.quoteForm().submitting()).toBe(true);
      expect(button().getAttribute('aria-disabled')).toBe('true');
      expect(button().textContent).toContain('Creating…');
      expect(content('[role="status"]')).toBe('Creating quote…');
      expect(author().readOnly).toBe(true);
      await submit(); // ignored while saving; expectOne below proves it

      const request = http.expectOne('/api/quotes');
      expect(request.request.method).toBe('POST');
      expect(request.request.body).toEqual({ author: 'Ada Lovelace', text: 'A  quote.' });
      request.flush(
        { id: 9, author: 'Ada Lovelace', text: 'A  quote.' },
        { status: 201, statusText: 'Created' },
      );
      await submissionToFinish();

      expect(content('[role="status"]')).toBe('Quote #9 by Ada Lovelace was created.');
      expect(component.model()).toEqual({ author: '', text: '' });
      expect(author().value).toBe('');
      expect(text().value).toBe('');
      expect(shownState('author')).toEqual(['Pristine', 'Untouched', 'Invalid']);
      expect(el.querySelector('.field-error')).toBeNull();
      expect(author().readOnly).toBe(false);
      expect(button().getAttribute('aria-disabled')).toBe('false');
    });

    it('maps the PascalCase errors of a 400 to their fields until each is edited', async () => {
      await submitValid();
      await respond(400, { errors: { Author: ['Bad author.'], Text: ['Bad text.'] } });

      expect(authorError()).toBe('Bad author.');
      expect(textError()).toBe('Bad text.');
      expect(submitError()).toBe('');
      expect(document.activeElement).toBe(author());

      await input(author(), 'Ada');
      expect(authorError()).toBe('');
      expect(textError()).toBe('Bad text.');

      await input(text(), 'Another quote.');
      await submit();
      await respond(201, { id: 1, author: 'Ada', text: 'Another quote.' });
      expect(content('[role="status"]')).toBe('Quote #1 by Ada was created.');
    });

    it('announces a server error for the field that already has focus', async () => {
      author().focus();
      await submitValid();
      await respond(400, { errors: { Author: ['Bad author.'] } });
      expect(announcement()).toBe('Bad author.');
    });

    it.each([
      [400, 'Could not create the quote. The Quotes API returned 400.'], // no field errors in it
      [401, 'You need to sign in before you can create a quote.'],
      [403, 'Your account is not allowed to create quotes.'],
      [500, 'Could not create the quote. The Quotes API returned 500.'],
    ])('keeps the input and explains HTTP %i', async (status, message) => {
      await submitValid();
      await respond(status);

      expect(submitError()).toBe(message);
      // Not even whitespace: the CSS relies on :empty.
      expect(el.querySelector('[role="status"]')!.textContent).toBe('');
      expect(author().value).toBe('Ada Lovelace');
      expect(shownState('author')).toEqual(['Dirty', 'Touched', 'Valid']);
    });

    it('explains a network failure and allows retrying the unchanged quote', async () => {
      await submitValid();
      http.expectOne('/api/quotes').error(new ProgressEvent('error'));
      await submissionToFinish();
      expect(submitError()).toBe('Could not reach the Quotes API. Your quote was not saved.');

      await submit();
      expect(submitError()).toBe('');
      await respond(201, { id: 1, author: 'Ada Lovelace', text: 'A quote.' });
      expect(content('[role="status"]')).toBe('Quote #1 by Ada Lovelace was created.');
    });

    it('shows a safe message for an unexpected error', async () => {
      vi.spyOn(TestBed.inject(QuotesApiService), 'createQuote').mockReturnValue(
        throwError(() => new Error('internal detail')),
      );
      await submitValid();
      await submissionToFinish();
      expect(submitError()).toBe('Something went wrong while creating the quote.');
      expect(component.quoteForm().submitting()).toBe(false);
    });

    it('cancels the request when the component is destroyed', async () => {
      await submitValid();
      const request = http.expectOne('/api/quotes');
      fixture.destroy();
      expect(request.cancelled).toBe(true);
    });
  });
});

describe('SignalQuoteForm routing', () => {
  afterEach(() => sessionStorage.clear());

  it('is linked from the dashboard, which keeps the Reactive Forms version, and links back', async () => {
    sessionStorage.setItem(
      AUTH_STORAGE_KEY,
      JSON.stringify({ accessToken: 'access-1', refreshToken: 'refresh-1' }),
    );
    TestBed.configureTestingModule({
      providers: [provideRouter(routes), provideHttpClient(), provideHttpClientTesting()],
    });
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/', QuotesDashboard);
    const page = harness.routeNativeElement!;
    expect(page.querySelector('a[href="/signal-quote-form"]')).not.toBeNull();
    expect(page.querySelector('app-create-quote-form')).not.toBeNull();

    await harness.navigateByUrl('/signal-quote-form', SignalQuoteForm);
    expect(harness.routeNativeElement!.querySelector('a')!.getAttribute('href')).toBe('/');
  });
});
