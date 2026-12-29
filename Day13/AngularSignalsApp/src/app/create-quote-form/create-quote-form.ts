import { HttpErrorResponse } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  Injector,
  afterNextRender,
  inject,
  output,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import {
  AbstractControl,
  FormControl,
  FormGroup,
  ReactiveFormsModule,
  ValidationErrors,
  ValidatorFn,
} from '@angular/forms';
import { Router, RouterLink } from '@angular/router';

import { AuthService } from '../auth/auth.service';
import { Quote } from '../quotes/quote.model';
import { QuotesApiService } from '../quotes/quotes-api.service';

/** Same limits as `Quote.MaxAuthorLength` and `Quote.MaxTextLength` in the backend. */
export const MAX_AUTHOR_LENGTH = 200;
export const MAX_TEXT_LENGTH = 1000;

type FieldName = 'author' | 'text';

@Component({
  selector: 'app-create-quote-form',
  imports: [ReactiveFormsModule, RouterLink],
  templateUrl: './create-quote-form.html',
  styleUrl: './create-quote-form.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CreateQuoteForm {
  private readonly api = inject(QuotesApiService);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);

  private readonly authorInput = viewChild.required<ElementRef<HTMLInputElement>>('authorInput');
  private readonly textInput = viewChild.required<ElementRef<HTMLTextAreaElement>>('textInput');

  readonly isAuthenticated = inject(AuthService).isAuthenticated;

  /** Emits the saved quote so the parent can refresh its own data. */
  readonly created = output<Quote>();

  readonly maxAuthorLength = MAX_AUTHOR_LENGTH;
  readonly maxTextLength = MAX_TEXT_LENGTH;

  // --- Form configuration ---------------------------------------------------
  readonly form = new FormGroup({
    author: new FormControl('', {
      nonNullable: true,
      validators: quoteField('Author', MAX_AUTHOR_LENGTH, normalizeAuthor),
    }),
    text: new FormControl('', {
      nonNullable: true,
      validators: quoteField('Quote text', MAX_TEXT_LENGTH, normalizeText),
    }),
  });

  // --- Submission state -----------------------------------------------------
  readonly submitting = signal(false);
  readonly submitError = signal('');
  readonly successMessage = signal('');
  /** Screen-reader-only copy of a field error, used when focus is already on that field. */
  readonly fieldAnnouncement = signal('');

  /**
   * The message to show for a field, or '' while it is valid or the user has not edited and left it.
   * `touched` alone is not enough: after a successful save the emptied field can still have focus,
   * and leaving it would report a missing value. `form.reset()` clears `dirty`, which prevents that.
   */
  errorFor(field: FieldName): string {
    const control = this.form.controls[field];
    return control.touched && control.dirty ? (control.getError('message') ?? '') : '';
  }

  /** Where the login page sends the user back to: the page this form is on. */
  returnUrl(): string {
    return this.router.url;
  }

  submit(): void {
    if (this.submitting()) {
      return;
    }
    if (!this.isAuthenticated()) {
      void this.router.navigate(['/login'], { queryParams: { returnUrl: this.returnUrl() } });
      return;
    }
    this.submitError.set('');
    this.successMessage.set('');
    this.fieldAnnouncement.set('');

    if (this.form.invalid) {
      // Submitting shows every error, including those of fields the user never edited.
      this.form.markAllAsTouched();
      this.form.markAllAsDirty();
      this.focusFirstInvalidField();
      return;
    }

    const { author, text } = this.form.getRawValue();
    this.submitting.set(true);
    this.api
      .createQuote({ author: normalizeAuthor(author), text: normalizeText(text) })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (quote) => {
          this.submitting.set(false);
          this.form.reset();
          this.successMessage.set(`Quote #${quote.id} by ${quote.author} was created.`);
          this.created.emit(quote);
        },
        error: (error: unknown) => {
          this.submitting.set(false);
          if (this.applyServerFieldErrors(error)) {
            this.focusFirstInvalidField();
          } else {
            this.submitError.set(describeCreateError(error));
          }
        },
      });
  }

  /**
   * Shows the field errors of a 400 ValidationProblem next to their inputs. They clear as soon as
   * the user edits the field, because Angular then re-runs the validators.
   */
  private applyServerFieldErrors(error: unknown): boolean {
    if (!(error instanceof HttpErrorResponse) || error.status !== 400) {
      return false;
    }
    let applied = false;
    // The backend uses C# property names as keys ("Author", "Text").
    for (const [key, messages] of Object.entries<string[]>(error.error?.errors ?? {})) {
      const field = key.toLowerCase();
      if (field === 'author' || field === 'text') {
        const control = this.form.controls[field];
        control.setErrors({ message: messages[0] });
        control.markAsTouched();
        applied = true;
      }
    }
    return applied;
  }

  /**
   * Waits for the error to render, so assistive technology reads it with the focused field.
   * If the field already has focus (submitting with Enter), focus() does nothing, so the error is
   * announced through a live region instead. Only one of the two happens, to avoid repetition.
   */
  private focusFirstInvalidField(): void {
    const field: FieldName = this.form.controls.author.invalid ? 'author' : 'text';
    const input = (field === 'author' ? this.authorInput() : this.textInput()).nativeElement;
    afterNextRender(
      () => {
        if (input.ownerDocument.activeElement === input) {
          this.fieldAnnouncement.set(this.errorFor(field));
        } else {
          input.focus();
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
 * Mirrors the length and letter-or-digit rules of the backend's `Quote.Validate`, reporting the
 * first problem as `{ message }`. Its control-character rule is left to the server's 400 response.
 */
function quoteField(
  label: string,
  maxLength: number,
  normalize: (value: string) => string,
): ValidatorFn {
  return (control: AbstractControl<string>): ValidationErrors | null => {
    const value = normalize(control.value);
    if (!value) {
      return { message: `${label} is required.` };
    }
    if (value.length > maxLength) {
      return { message: `${label} must be ${maxLength} characters or fewer.` };
    }
    if (!/[\p{L}\p{Nd}]/u.test(value)) {
      return { message: `${label} must contain at least one letter or digit.` };
    }
    return null;
  };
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
