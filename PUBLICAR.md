# Publicar uma atualização da campanha

1. Edite os fontes em Preparar. Aumente a versão de quatro números em AssemblyVersion e a versão do atributo BepInPlugin em Dupla.cs. O cliente aceita apenas versões posteriores à instalada.
2. Execute `python publicar.py` na cópia do repositório. O script gera canal/campanha.zip e canal/estavel.txt.
3. Teste a nova versão em uma cópia do perfil com os dois jogadores. Inclua as mudanças nos fontes e nos dois arquivos do canal em um commit assinado com uma chave que o GitHub reconheça. Por exemplo, use `git add Preparar canal`, `git commit -S -m "Publica a versão da campanha"` e `git push origin main`. Outra opção é subir o ZIP e os fontes primeiro e editar estavel.txt por último no site do GitHub, usando o manifesto gerado. Confira o selo Verified no commit que modificou o manifesto.
4. Abra o jogo com um perfil de teste que ainda use a versão anterior. Confira a versão de Dupla.dll nos dois perfis. Depois divulgue as notas da atualização.

O canal estável acompanha o último commit de main que modificou canal/estavel.txt. O cliente consulta a verificação de assinatura do GitHub, fixa os downloads ao identificador desse commit e confere o SHA-256 do ZIP. A instalação inicial 1.5.0 já acompanha o instalador. O canal entrega os cinco fontes de campanha e o esquema de progresso compilado dentro de Dupla.dll. Uma mudança no próprio inicializador, nas dependências ou no mod XvX base exige uma nova edição do instalador.

Para interromper a distribuição de uma versão que já chegou aos jogadores, publique a correção com número superior. O cliente só substitui a DLL da campanha após compilação bem-sucedida contra o jogo local e conferência da versão. Para desativar a consulta em um PC, crie um arquivo vazio chamado atualizacao-desativada.txt dentro de XvX-PTBR.
