# Pester v5 tests for .github/workflows/ci.yml
# CI の job を分けても、公開前の必須チェックと配布物の検証の範囲が欠けないことを固定する（#612）。

BeforeAll {
    $script:Workflow = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..' '.github' 'workflows' 'ci.yml') -Raw -Encoding utf8
    $jobsSection = ($script:Workflow -split '(?m)^jobs:\s*$')[1]
    $script:Jobs = @([regex]::Matches($jobsSection, '(?m)^  ([A-Za-z0-9_-]+):\s*$') | ForEach-Object { $_.Groups[1].Value })
}

Describe 'CI の workflow' {
    It '公開前の必須チェックの既定値は、計測の job を除く全ての job と一致する' {
        $parameter = (Get-Command (Join-Path $PSScriptRoot 'Assert-CiChecksPassed.ps1')).ScriptBlock.Ast.ParamBlock.Parameters |
            Where-Object { $_.Name.VariablePath.UserPath -eq 'RequiredChecks' }
        $required = @($parameter.DefaultValue.SubExpression.Statements[0].PipelineElements[0].Expression.Elements.Value)

        ($required | Sort-Object) | Should -Be (@($script:Jobs | Where-Object { $_ -ne 'timing-report' }) | Sort-Object)
    }

    It '配布物の検証は、MSI と MSIX の両方を実行する' {
        $targets = @([regex]::Matches($script:Workflow, '-Scenario distribution-install -DistributionTarget (\w+)') |
                ForEach-Object { $_.Groups[1].Value })

        ($targets | Sort-Object) | Should -Be @('Msi', 'Msix')
    }
}
