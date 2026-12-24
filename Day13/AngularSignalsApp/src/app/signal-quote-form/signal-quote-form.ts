import { HttpErrorResponse } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  Injector,
  afterNextRender,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import {
  FieldTree,
  FormField,
  FormRoot,
  PathKind,
  SchemaPath,
  SchemaPathRules,
  ValidationError,
  form,
  maxLengthError,
  readonly,
  required,
  requiredError,
  validate,
} from '@angular/forms/signals';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';

import { MAX_AUTHOR_LENGTH, MAX_TEXT_LENGTH } from '../create-quote-form/create-quote-form';
import { CreateQuoteRequest, Quote } from '../quotes/quote.model';
import { QuotesApiService } from '../quotes/quotes-api.service';

const EMPTY_QUOTE: CreateQuoteRequest = { author: '', text: '' };

/** The Signal Forms (experimental API) counterpart of `CreateQuoteForm`. */
@Component({
  selector: 'app-signal-quote-form',
  imports: [FormField, FormRoot, RouterLink],
  templateUrl: './signal-quote-form.html',
  styleUrl: './signal-quote-form.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SignalQuoteForm {
  private readonly api = inject(QuotesApiService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);

  readonly maxAuthorLength = MAX_AUTHOR_LENGTH;
  readonly maxTextLength = MAX_TEXT_LENGTH;

  // --- Form configuration ---------------------------------------------------
  /** The form reads and writes this signal directly; it holds no copy of the values. */
  readonly model = signal<CreateQuoteRequest>(EMPTY_QUOTE);

  readonly quoteForm = form(
    this.model,
    (path) => {
      quoteField(path.author, 'Author', MAX_AUTHOR_LENGTH, normalizeAuthor);
      quoteField(path.text, 'Quote text', MAX_TEXT_LENGTH, normalizeText);
      // Applies to both fields, so edits made while saving are not lost to the reset.
      readonly(path, ({ state }) => state.submitting());
    },
    {
      submission: {
        action: () => this.save(),
        onInvalid: () => {
          this.clearMessages();
          this.focusFirstInvalidField();
        },
      },
    },
  );

  // --- Messages that are not part of the form's own state ---------------------
  readonly submitError = signal('');
  readonly successMessage = signal('');
  /** Screen-reader-only copy of a field error, used when focus is already on that field. */
  readonly fieldAnnouncement = signal('');

  /** The message to show for a field, or '' while it is valid or not yet visited. */
  errorFor(field: FieldTree<string>): string {
    const state = field();
    return state.touched() ? (state.errors()[0]?.message ?? '') : '';
  }

  /**
   * Runs only when the form is valid and not already submitting. Returned errors are shown on their
   * fields until those are edited. It must not reject: `FormRoot` does not handle rejections.
   */
  private async save(): Promise<ValidationError.WithOptionalFieldTree[] | undefined> {
    this.clearMessages();
    const { author, text } = this.model();

    let quote: Quote | null;
    try {
      quote = await firstValueFrom(
        this.api
          .createQuote({ author: normalizeAuthor(author), text: normalizeText(text) })
          .pipe(takeUntilDestroyed(this.destroyRef)),
        { defaultValue: null },
      );
    } catch (error: unknown) {
      const fieldErrors = this.serverFieldErrors(error);
      if (fieldErrors.length > 0) {
        this.focusFirstInvalidField();
        return fieldErrors;
      }
      // Not returned as a form-level error: that would keep the form invalid until a value changes,
      // so the user could not retry the same quote after, say, a network failure.
      this.submitError.set(describeCreateError(error));
      return undefined;
    }

    // Null means the component was destroyed, which cancels the request.
    if (quote) {
      this.quoteForm().reset(EMPTY_QUOTE);
      this.successMessage.set(`Quote #${quote.id} by ${quote.author} was created.`);
    }
    return undefined;
  }

  /** Maps the field errors of a 400 ValidationProblem to the matching form fields. */
  private serverFieldErrors(error: unknown): ValidationError.WithOptionalFieldTree[] {
    if (!(error instanceof HttpErrorResponse) || error.status !== 400) {
      return [];
    }
    // The backend uses C# property names as keys.
    const fields = { Author: this.quoteForm.author, Text: this.quoteForm.text };
    return Object.entries(fields).flatMap(([key, fieldTree]) => {
      const message: string | undefined = error.error?.errors?.[key]?.[0];
      return message ? [{ kind: 'server', message, fieldTree }] : [];
    });
  }

  private clearMessages(): void {
    this.submitError.set('');
    this.successMessage.set('');
    this.fieldAnnouncement.set('');
  }

  /**
   * Waits for the error to render, so assistive technology reads it with the focused field.
   * If the field already has focus (submitting with Enter), focusing it does nothing, so the error
   * is announced through a live region instead. Only one of the two happens, to avoid repetition.
   */
  private focusFirstInvalidField(): void {
    afterNextRender(
      () => {
        const { author, text } = this.quoteForm;
        const field = author().invalid() ? author : text;
        const element = field().formFieldBindings()[0]?.element;
        if (element && element.ownerDocument.activeElement === element) {
          this.fieldAnnouncement.set(this.errorFor(field));
        } else {
          field().focusBoundControl();
        }
      },
      { injector: this.injector },
    );
  }
}

/** The backend collapses whitespace runs in an author name before validating it. */
function normalizeAuthor(value: string): string {
  return value.trim().replace(/\s+/g, ' ');
}

function normalizeText(value: string): string {
  return value.trim();
}

/**
 * Mirrors the length and letter-or-digit rules of the backend's `Quote.Validate`, reporting one
 * problem at a time. Its control-character rule is left to the server's 400 response.
 *
 * The built-in `maxLength()` is not used because it counts the characters before normalization, and
 * because it sets the native `maxlength` attribute, with which browsers silently cut off pasted text.
 */
function quoteField(
  path: SchemaPath<string, SchemaPathRules.Supported, PathKind.Child>,
  label: string,
  maxLength: number,
  normalize: (value: string) => string,
): void {
  const requiredMessage = `${label} is required.`;
  required(path, { message: requiredMessage });

  validate(path, ({ value }) => {
    if (value() === '') {
      return undefined; // already reported by required()
    }
    const normalized = normalize(value());
    if (!normalized) {
      return requiredError({ message: requiredMessage });
    }
    if (normalized.length > maxLength) {
      return maxLengthError(maxLength, {
        message: `${label} must be ${maxLength} characters or fewer.`,
      });
    }
    if (!/[\p{L}\p{Nd}]/u.test(normalized)) {
      return {
        kind: 'letterOrDigit',
        message: `${label} must contain at least one letter or digit.`,
      };
    }
    return undefined;
  });
}

function describeCreateError(error: unknown): string {
  if (error instanceof HttpErrorResponse) {
    switch (error.status) {
      case 0:
        return 'Could not reach the Quotes API. Your quote was not saved.';
      case 401:
        return 'You need to sign in before you can create a quote.';
      case 403:
        return 'Your account is not allowed to create quotes.';
      default:
        return `Could not create the quote. The Quotes API returned ${error.status}.`;
    }
  }
  return 'Something went wrong while creating the quote.';
}
