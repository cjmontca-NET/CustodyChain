import { Component, computed, input } from '@angular/core';
import { Proposal } from '../core/models';

/**
 * What a proposal would do, in words. A redaction proposal only carries offsets (never the personal text), so what is
 * shown is how many findings of each kind and how sure the checks are.
 */
@Component({
  selector: 'app-proposal-details',
  template: `
    @if (proposal().kind === 'Classification') {
      <p style="margin: 0">
        Category <strong>{{ proposal().details.category }}</strong>
        <span class="muted"> · confidence {{ percent(proposal().confidence) }}</span>
      </p>
      @if (proposal().details.summary) {
        <p class="muted" style="margin: 0.25rem 0 0">{{ proposal().details.summary }}</p>
      }
    } @else {
      <p style="margin: 0">
        <strong>{{ spanCount() }}</strong> {{ spanCount() === 1 ? 'span' : 'spans' }} to remove
        <span class="muted"> · lowest confidence {{ percent(proposal().confidence) }}</span>
      </p>
      <p class="row" style="margin: 0.35rem 0 0">
        @for (t of types(); track t.type) {
          <span class="badge badge-neutral">{{ t.type }} × {{ t.count }}</span>
        }
      </p>
    }
  `,
})
export class ProposalDetailsComponent {
  readonly proposal = input.required<Proposal>();

  protected readonly spanCount = computed(() => this.proposal().details.spans?.length ?? 0);
  protected readonly types = computed(() => {
    const counts = new Map<string, number>();
    for (const span of this.proposal().details.spans ?? []) {
      counts.set(span.type, (counts.get(span.type) ?? 0) + 1);
    }
    return [...counts].map(([type, count]) => ({ type, count }));
  });

  protected percent(value: number): string {
    return `${Math.round(value * 100)}%`;
  }
}
