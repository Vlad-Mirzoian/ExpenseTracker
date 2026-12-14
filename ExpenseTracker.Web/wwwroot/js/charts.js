// Charts of spending and income by month. Each <canvas data-chart="trend" data-source="id">
// reads its data from <script type="application/json" id="id">: labels, titles, expenses,
// income and urls (the page of each month). The same numbers are in a table next to the chart.
(() => {
    'use strict';

    if (typeof Chart === 'undefined') {
        return;
    }

    const money = new Intl.NumberFormat('uk-UA', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
    const compact = new Intl.NumberFormat('uk-UA', { notation: 'compact', maximumFractionDigits: 1 });
    const reducedMotion = window.matchMedia('(prefers-reduced-motion: reduce)').matches;

    // Axis labels and tooltips in the interface face.
    Chart.defaults.font.family = getComputedStyle(document.body).fontFamily;

    // Colours come from the stylesheet (Styles/app.css), so that charts follow its palette.
    function color(name) {
        return getComputedStyle(document.documentElement).getPropertyValue(`--color-${name}`).trim();
    }

    function signed(value) {
        const sign = value > 0 ? '+' : value < 0 ? '−' : '';
        return `${sign}${money.format(Math.abs(value))} грн`;
    }

    function trend(canvas) {
        const source = document.getElementById(canvas.dataset.source || '');
        if (!source || Chart.getChart(canvas)) {
            return;
        }
        const data = JSON.parse(source.textContent || '{}');
        const ink = color('chart-ink');
        const bar = {
            maxBarThickness: 16,
            borderRadius: 4,
            borderSkipped: 'start',
            categoryPercentage: 0.7,
            barPercentage: 0.85,
        };

        const series = [
            { label: 'Витрати', data: data.expenses, backgroundColor: color('expense'), ...bar },
            { label: 'Надходження', data: data.income, backgroundColor: color('income'), ...bar },
        ];
        // A series with nothing in it (no income in a spending category) is left out, and so is
        // the legend when one series remains: the heading above the chart names it.
        const shown = series.filter((s) => s.data.some((value) => value !== 0));
        const datasets = shown.length > 0 ? shown : series;

        new Chart(canvas, {
            type: 'bar',
            data: {
                labels: data.labels,
                datasets,
            },
            options: {
                responsive: true,
                maintainAspectRatio: false,
                animation: reducedMotion ? false : undefined,
                // One tooltip lists both series of the month under the pointer.
                interaction: { mode: 'index', intersect: false },
                scales: {
                    x: {
                        grid: { display: false },
                        border: { color: color('chart-axis') },
                        // Level labels: Chart.js leaves some out when they do not fit.
                        ticks: { color: ink, maxRotation: 0, autoSkipPadding: 12 },
                    },
                    y: {
                        beginAtZero: true,
                        border: { display: false },
                        grid: { color: color('chart-grid') },
                        ticks: { color: ink, maxTicksLimit: 5, callback: (value) => compact.format(value) },
                    },
                },
                plugins: {
                    legend: {
                        display: datasets.length > 1,
                        position: 'top',
                        align: 'start',
                        labels: { color: ink, boxWidth: 12, boxHeight: 12 },
                    },
                    // Ink on paper, turned over: dark on a light page, light on a dark one.
                    tooltip: {
                        backgroundColor: color('ink'),
                        titleColor: color('paper'),
                        bodyColor: color('paper'),
                        footerColor: color('paper'),
                        boxWidth: 10,
                        boxHeight: 10,
                        boxPadding: 4,
                        callbacks: {
                            title: (items) => data.titles[items[0].dataIndex],
                            // A square of the series colour, as in the legend.
                            labelColor: (item) => ({
                                borderColor: item.dataset.backgroundColor,
                                backgroundColor: item.dataset.backgroundColor,
                                borderRadius: 2,
                            }),
                            label: (item) => `${item.dataset.label}: ${money.format(item.raw)} грн`,
                            footer: (items) => {
                                const index = items[0].dataIndex;
                                return `Сальдо: ${signed(data.income[index] - data.expenses[index])}`;
                            },
                        },
                    },
                },
                onClick: (event, elements) => {
                    const url = elements.length > 0 ? data.urls[elements[0].index] : null;
                    if (url) {
                        window.location.assign(url);
                    }
                },
                onHover: (event, elements) => {
                    event.native.target.style.cursor = elements.length > 0 ? 'pointer' : 'default';
                },
            },
        });
    }

    function init(root) {
        root.querySelectorAll('canvas[data-chart="trend"]').forEach(trend);
    }

    init(document);
    // Results replaced by htmx bring new canvases.
    document.addEventListener('htmx:load', (event) => init(event.detail.elt));
    // The colours come from the theme: draw the charts again when it changes (see app.js).
    document.addEventListener('themechange', () => {
        document.querySelectorAll('canvas[data-chart="trend"]').forEach((canvas) => {
            Chart.getChart(canvas)?.destroy();
            trend(canvas);
        });
    });
})();
