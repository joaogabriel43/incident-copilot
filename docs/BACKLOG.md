# Backlog (Fora do Escopo Atual)

Ideias registradas durante os sprints, **não implementadas** para respeitar o escopo.

- Correção automática de problemas no banco de destino (ex.: aplicar índice sugerido).
- Integração com Jira, Slack ou PagerDuty.
- Autenticação, autorização e auditoria por usuário.
- Suporte a múltiplas empresas / bancos-alvo (multi-tenancy).
- Orquestração multiagente ou múltiplas rodadas iterativas de diagnóstico.
- Migrações EF Core formais para `CopilotDb` (em vez de `EnsureCreated`).
- Manifestos Kubernetes / Helm.
- Fine-tuning ou treinamento de modelo próprio.
- Novo conjunto cego `final-v2` (separado do `final.json` histórico da v1) para medir `v2-candidate` sem contaminação.
- Limpar/isolar cache de DMV de índice ausente (`dbo.OrderItems(ProductId)`) entre cenários na avaliação e conceder metadados de tabela ao `diag_reader` caso o diagnóstico precise exibir `TableName`.
- Avaliar aumento de `maxOutputTokens` acima de `768` (para evitar truncamento de `$.unknown.missing` observado em `DEV-06`/`DEV-11`/`DEV-18`).
