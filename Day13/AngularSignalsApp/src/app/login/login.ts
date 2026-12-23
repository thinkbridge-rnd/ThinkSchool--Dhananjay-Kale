import { HttpErrorResponse } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';

import { AuthService } from '../auth/auth.service';

@Component({
  selector: 'app-login',
  imports: [ReactiveFormsModule, RouterLink],
  templateUrl: './login.html',
  styleUrl: './login.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class Login {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);

  private readonly emailInput = viewChild.required<ElementRef<HTMLInputElement>>('emailInput');
  private readonly passwordInput =
    viewChild.required<ElementRef<HTMLInputElement>>('passwordInput');

  readonly form = new FormGroup({
    email: new FormControl('', {
      nonNullable: true,
      validators: [Validators.required, Validators.email],
    }),
    password: new FormControl('', { nonNullable: true, validators: Validators.required }),
  });

  readonly submitting = signal(false);
  readonly submitError = signal('');

  /** The message to show for the email, or '' while it is valid or not yet visited. */
  emailError(): string {
    const { email } = this.form.controls;
    if (!email.touched || email.valid) {
      return '';
    }
    return email.hasError('required') ? 'Email is required.' : 'Enter a valid email address.';
  }

  passwordError(): string {
    const { password } = this.form.controls;
    return password.touched && password.invalid ? 'Password is required.' : '';
  }

  submit(): void {
    if (this.submitting()) {
      return;
    }
    this.submitError.set('');

    if (this.form.invalid) {
      this.form.markAllAsTouched();
      const firstInvalid = this.form.controls.email.invalid
        ? this.emailInput()
        : this.passwordInput();
      firstInvalid.nativeElement.focus();
      return;
    }

    const { email, password } = this.form.getRawValue();
    this.submitting.set(true);
    this.auth
      .login(email, password)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => void this.router.navigateByUrl('/'),
        error: (error: unknown) => {
          this.submitting.set(false);
          this.submitError.set(describeLoginError(error));
        },
      });
  }
}

function describeLoginError(error: unknown): string {
  if (error instanceof HttpErrorResponse) {
    if (error.status === 0) {
      return 'Could not reach the server. Check your connection and try again.';
    }
    if (error.status === 400 || error.status === 401) {
      return 'The email or password is incorrect.';
    }
    if (error.status >= 500) {
      return `The server could not process the login (HTTP ${error.status}). Try again later.`;
    }
  }
  return 'Something went wrong while logging in. Try again.';
}
