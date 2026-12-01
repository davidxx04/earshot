<script lang="ts">
  import { t } from '../../lib/i18n';
  import Message from './Message.svelte';
</script>

<!-- The QR carries the key of the PC, which is how the phone finds it and knows it: there is no other way in. -->
<div data-testid="pairing">
  <Message title={t('pairTitle')} text={t('pairHint')} />
</div>
