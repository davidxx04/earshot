<script lang="ts">
  import { language } from '../../lib/i18n';
  import { call, type Device } from '../api';
  import { t } from '../texts';

  /** How many phones the status counts: when it changes, the list is read again. */
  let { count, onadd }: { count: number; onadd: () => void } = $props();

  let devices = $state<Device[] | null>(null);

  const date = (iso: string) => new Date(iso).toLocaleString(language, { dateStyle: 'medium', timeStyle: 'short' });

  async function load() {
    devices = await call<Device[]>('GET', '/devices');
  }

  async function revoke(id: string) {
    await call('DELETE', `/devices/${id}`);
    await load();
  }

  $effect(() => {
    void count;
    void load();
  });
</script>

<section class="phones">
  <div class="title">
    <h2>{t('devices')}</h2>
    <button class="quiet" onclick={onadd}>{t('phoneAnother')}</button>
  </div>
  {#if devices?.length === 0}
    <p class="muted">{t('noDevices')}</p>
  {/if}
  {#each devices ?? [] as device (device.id)}
    <div class="device" data-testid="device">
      <div>
        <p>{device.name}</p>
        <p class="muted small">{t('pairedAt', date(device.pairedAt))}, {t('lastSeen', date(device.lastSeen))}</p>
      </div>
      <button class="danger" onclick={() => revoke(device.id)}>{t('revoke')}</button>
    </div>
  {/each}
</section>

<style>
  .phones {
    display: grid;
    gap: 0.4rem;
  }

  .title {
    display: flex;
    align-items: baseline;
    justify-content: space-between;
    gap: 1rem;
    padding-bottom: 0.4rem;
  }

  .device {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 1rem;
    padding: 0.8rem 0.8rem 0.8rem 1.1rem;
    border-radius: 0.9rem;
    background: var(--panel);
  }

  .small {
    font-size: 0.82rem;
  }
</style>
