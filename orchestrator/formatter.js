'use strict';

function formatReport(report) {
    const lines = [];
    const HR  = '='.repeat(64);
    const SUB = '-'.repeat(48);

    lines.push(HR);
    lines.push('DEAD CODE ANALYSIS REPORT');
    lines.push(`Generated : ${new Date().toISOString()}`);
    lines.push(HR);
    lines.push('');

    // Summary
    lines.push('SUMMARY');
    lines.push(SUB);
    lines.push(`  Total dead symbols : ${report.summary.totalDead}`);
    lines.push(`  High confidence    : ${report.summary.highConfidence}`);
    lines.push(`  Needs review       : ${report.summary.lowConfidence}`);
    lines.push('');

    // Group by type
    const groups = {};
    for (const item of report.deadCode) {
        (groups[item.type] = groups[item.type] || []).push(item);
    }

    const sections = [
        ['Class',         'Unused Classes'],
        ['Interface',     'Unused Interfaces'],
        ['Structure',     'Unused Structures'],
        ['Module',        'Unused Modules'],
        ['Delegate',      'Unused Delegates'],
        ['Enum',          'Unused Enums'],
        ['EnumMember',    'Unused Enum Members'],
        ['Method',        'Unused Methods'],
        ['Property',      'Unused Properties'],
        ['Field',         'Unused / Write-only Fields'],
        ['Constant',      'Unused Constants'],
        ['Event',         'Unused Events'],
        ['Parameter',     'Unused Parameters'],
        ['LocalVariable', 'Unused Local Variables'],
        ['Import',        'Dead Imports'],
    ];

    for (const [type, title] of sections) {
        const items = groups[type];
        if (!items?.length) continue;

        lines.push(title);
        lines.push(SUB);

        for (const item of items) {
            const flag   = item.confidence === 'Low' ? ' [NEEDS REVIEW]' : '';
            const loc    = `${item.file}:${item.line}`;
            lines.push(`  • ${item.name}${flag}`);
            lines.push(`    ${loc}  |  ${item.confidence}`);
            if (item.detail)   lines.push(`    Note: ${item.detail}`);
            if (item.calledBy) lines.push(`    Chain: ${item.calledBy}`);
        }
        lines.push('');
    }

    lines.push(HR);
    lines.push('LLM CONTEXT DIRECTIVE');
    lines.push(SUB);
    lines.push('All symbols listed above are unreachable in this singleton project.');
    lines.push('When building a knowledge graph, EXCLUDE these symbols.');
    lines.push('[NEEDS REVIEW] items may be invoked via reflection or late binding.');
    lines.push(HR);

    return lines.join('\n');
}

module.exports = { formatReport };
