import fs from 'node:fs';
import path from 'node:path';
const root = path.resolve(import.meta.dirname, '..');
const shared = path.resolve(root, '../Shared');
fs.mkdirSync(path.join(root, 'syntaxes'), {recursive:true});
for (const file of ['rune.tmLanguage.json','slang.tmLanguage.json','scroll.tmLanguage.json']) fs.copyFileSync(path.join(shared,file),path.join(root,'syntaxes',file));
for (const file of ['language-configuration.json','scroll-language-configuration.json','SLANG-GRAMMAR-LICENSE.txt','APACHE-2.0.txt','YAMLDOTNET-LICENSE.txt','THIRD-PARTY-NOTICES.md']) fs.copyFileSync(path.join(shared,file),path.join(root,file));
fs.writeFileSync(path.join(root,'slang-language-configuration.json'),JSON.stringify({comments:{lineComment:'//',blockComment:['/*','*/']},brackets:[['{','}'],['(',')'],['[',']']],autoClosingPairs:[{open:'{',close:'}'},{open:'(',close:')'},{open:'[',close:']'}]},null,2));


