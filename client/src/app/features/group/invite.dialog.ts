import { Clipboard } from '@angular/cdk/clipboard';
import { DIALOG_DATA, DialogRef } from '@angular/cdk/dialog';
import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api, messageOf } from '../../core/api';
import { Invite } from '../../core/models';
import { GroupStore } from './group.store';

@Component({
  selector: 'app-invite-dialog',
  imports: [FormsModule, DatePipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="dialog-panel space-y-4">
      <h2 id="invite-title" class="text-xl font-bold">Invite someone</h2>
      @if (!invite()) {
        <fieldset class="space-y-2">
          <legend class="label">Who is the link for?</legend>
          @for (member of placeholders(); track member.id) {
            <label class="flex items-center gap-2 text-sm">
              <input type="radio" name="for" class="accent-brand-600" [value]="member.id" [(ngModel)]="forMember" />
              {{ member.displayName }} <span class="text-ink/50">(already in the group, not joined yet)</span>
            </label>
          }
          <label class="flex items-center gap-2 text-sm">
            <input type="radio" name="for" class="accent-brand-600" [value]="null" [(ngModel)]="forMember" />
            Anyone new (they join as themselves)
          </label>
        </fieldset>
        <div class="space-y-2 border-t border-black/5 pt-4">
          <label class="label" for="new-member">Or add a person by name first</label>
          <div class="flex gap-2">
            <input id="new-member" class="input" [(ngModel)]="newName" maxlength="60" placeholder="Name" />
            <button type="button" class="btn-outline" (click)="addPerson()" [disabled]="busy() || !newName.trim()">Add</button>
          </div>
        </div>
        @if (error()) {
          <p class="field-error text-sm" role="alert">{{ error() }}</p>
        }
        <div class="flex justify-end gap-2">
          <button type="button" class="btn-ghost" (click)="dialog.close()">Close</button>
          <button type="button" class="btn-primary" (click)="create()" [disabled]="busy()">Create link</button>
        </div>
      } @else {
        @let link = invite()!;
        <p class="text-sm text-ink/70">
          Send this link{{ link.forMember ? ' to ' + link.forMember : '' }}. It works until {{ link.expiresAt | date: 'd MMM, HH:mm' }}.
          @if (link.forMember) { Once they join, everything already added for {{ link.forMember }} becomes theirs. }
        </p>
        <div class="flex gap-2">
          <input class="input font-mono text-xs" [value]="link.url" readonly aria-label="Invite link" (focus)="$any($event.target).select()" />
          <button type="button" class="btn-primary" (click)="copy(link.url)">{{ copied() ? 'Copied' : 'Copy' }}</button>
        </div>
        @if (canShare) {
          <button type="button" class="btn-outline w-full" (click)="share(link)">Share…</button>
        }
        <div class="flex justify-end">
          <button type="button" class="btn-ghost" (click)="dialog.close()">Done</button>
        </div>
      }
    </div>
  `,
})
export class InviteDialog {
  protected readonly dialog = inject(DialogRef);
  private readonly data = inject<{ store: GroupStore }>(DIALOG_DATA);
  private readonly api = inject(Api);
  private readonly clipboard = inject(Clipboard);

  protected readonly placeholders = computed(() => this.data.store.activeMembers().filter((m) => m.isPlaceholder));
  protected forMember: string | null = this.placeholders()[0]?.id ?? null;
  protected newName = '';
  protected readonly invite = signal<Invite | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly copied = signal(false);
  protected readonly canShare = typeof navigator !== 'undefined' && 'share' in navigator;

  protected async addPerson() {
    this.busy.set(true);
    try {
      const name = this.newName.trim();
      await this.data.store.addMember(name);
      this.newName = '';
      this.forMember = this.placeholders().find((m) => m.displayName === name)?.id ?? this.forMember;
    } catch (error) {
      this.error.set(messageOf(error));
    } finally {
      this.busy.set(false);
    }
  }

  protected async create() {
    this.busy.set(true);
    this.error.set(null);
    try {
      this.invite.set(await this.api.createInvite(this.data.store.groupId()!, this.forMember));
    } catch (error) {
      this.error.set(messageOf(error));
    } finally {
      this.busy.set(false);
    }
  }

  protected copy(url: string) {
    this.copied.set(this.clipboard.copy(url));
  }

  protected async share(link: Invite) {
    try {
      await navigator.share({ title: 'Join my group on Qisma', url: link.url });
    } catch {
      // The person closed the share sheet.
    }
  }
}
