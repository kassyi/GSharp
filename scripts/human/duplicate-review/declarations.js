'use strict';

// Whether a C# source text declares a method of a name, as the re-check of a finding in main reads it. A call is
// not a declaration: `return Name(x)`, `await Name(x)`, `new Name(x)`, `throw Name(x)`, `x = Name(y)`.

// The word before the name of a declaration is its return type; these words before a call are statements and operators
const NotATypeBeforeName = new Set([
  'return', 'await', 'new', 'throw', 'yield', 'else', 'case', 'in', 'is', 'as', 'not', 'and', 'or', 'when', 'out', 'ref',
  'using', 'lock', 'if', 'while', 'switch', 'foreach', 'for', 'catch', 'default', 'typeof', 'nameof', 'sizeof',
]);

/**
 * @param {string} text the source of one file
 * @param {string} name the simple name of the method
 */
function declaresMethod(text, name) {
  const escaped = name.replace(/[^\w]/g, '');
  if (escaped.length === 0) {
    return false;
  }
  const declaration = new RegExp(`([\\w<>\\[\\],.?]+)\\s+${escaped}\\s*(?:<[^>(]*>)?\\s*\\(`, 'g');
  for (const line of text.split('\n')) {
    declaration.lastIndex = 0;
    for (let match = declaration.exec(line); match; match = declaration.exec(line)) {
      if (!NotATypeBeforeName.has(match[1])) {
        return true;
      }
    }
  }
  return false;
}

module.exports = { declaresMethod };
