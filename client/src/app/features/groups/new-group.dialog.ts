import { DialogRef } from '@angular/cdk/dialog';
import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { FormArray, FormControl, NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Api, messageOf } from '../../core/api';
import { Group } from '../../core/models';
import { CURRENCY_CODES } from '../../core/money';

@Component({
  selector: 'app-new-group-dialog',
  imports: [ReactiveFormsModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <form class="dialog-panel space-y-4" [formGroup]="form" (ngSubmit)="save()" aria-labelledby="new-group-title">
      <h2 id="new-group-title" class="text-xl font-bold">New group</h2>
      <div>
        <label class="label" for="group-name">Name</label>
        <input id="group-name" class="input" formControlName="name" placeholder="Dahab trip, Flat 12…" cdkFocusInitial />
      </div>
      <div>
        <label class="label" for="group-currency">Currency</label>
        <select id="group-currency" class="input" formControlName="currencyCode">
          @for (code of currencies; track code) {
            <option [value]="code">{{ code }}</option>
          }
        </select>
        <p class="mt-1 text-xs text-ink/60">Balances are kept in this currency. Expenses can be in any currency.</p>
      </div>
      <fieldset>
        <legend class="label">Who else is in it?</legend>
        <p class="mb-2 text-xs text-ink/60">Just names for now. You can send each person an invite link later.</p>
        <div class="space-y-2">
          @for (member of members.controls; track member; let i = $index) {
            <div class="flex gap-2">
              <input class="input" [formControl]="member" [attr.aria-label]="'Person ' + (i + 2)" placeholder="Name" />
              <button type="button" class="btn-ghost" (click)="members.removeAt(i)" [attr.aria-label]="'Remove person ' + (i + 2)">✕</button>
            </div>
          }
        </div>
        <button type="button" class="btn-ghost mt-2 text-brand-700" (click)="addPerson()">+ Add a person</button>
      </fieldset>
      @if (error()) {
        <p class="field-error text-sm" role="alert">{{ error() }}</p>
      }
      <div class="flex justify-end gap-2">
        <button type="button" class="btn-ghost" (click)="dialog.close()">Cancel</button>
        <button type="submit" class="btn-primary" [disabled]="busy()">Create group</button>
      </div>
    </form>
  `,
})
export class NewGroupDialog {
  protected readonly dialog = inject<DialogRef<Group>>(DialogRef);
  private readonly api = inject(Api);
  private readonly fb = inject(NonNullableFormBuilder);
  protected readonly currencies = CURRENCY_CODES;
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  protected readonly members = new FormArray<FormControl<string>>([this.fb.control('')]);
  protected readonly form = this.fb.group({
    name: ['', [Validators.required, Validators.maxLength(80)]],
    currencyCode: ['EGP', Validators.required],
    members: this.members,
  });

  protected addPerson() {
    this.members.push(this.fb.control(''));
  }

  protected async save() {
    if (this.form.invalid) {
      this.error.set('Give the group a name.');
      return;
    }
    this.busy.set(true);
    try {
      const value = this.form.getRawValue();
      const group = await this.api.createGroup({
        name: value.name.trim(),
        currencyCode: value.currencyCode,
        members: value.members.map((m) => m.trim()).filter((m) => m.length > 0),
      });
      this.dialog.close(group);
    } catch (error) {
      this.error.set(messageOf(error));
    } finally {
      this.busy.set(false);
    }
  }
}
