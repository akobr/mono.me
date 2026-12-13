<script setup>
import DefaultTheme from 'vitepress/theme'

const { Layout } = DefaultTheme
</script>

<template>
  <Layout>
    <!-- The "Proudly powering" section under the features of the home page, off until a [company] is named again.
         To turn it back on, uncomment it, fill in [company], add its logo to docs/42for.net/public/ and list the
         logo under Trademarks in THIRD-PARTY-NOTICES.md.
    <template #home-features-after>
        <section id="special-sponsor">
            <span class="lead">Proudly powering</span>
            <a href="https://[company]/" target="_blank">
                <img
                height="42"
                src="/[company]_white.svg"
                alt="[company]"
                />
            </a>
            <span class="lead">[company's description]</span>
        </section>
    </template>
    -->
  </Layout>
</template>