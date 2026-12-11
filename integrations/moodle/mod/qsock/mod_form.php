<?php

defined('MOODLE_INTERNAL') || die();
require_once($CFG->dirroot . '/course/moodleform_mod.php');

class mod_qsock_mod_form extends moodleform_mod {
    public function definition(): void {
        $form = $this->_form;
        $form->addElement('header', 'general', get_string('general', 'form'));
        $form->addElement('text', 'name', get_string('name'), ['maxlength' => 255, 'size' => 48]);
        $form->setType('name', PARAM_TEXT);
        $form->addRule('name', null, 'required');
        $this->standard_intro_elements();
        $this->standard_coursemodule_elements();
        $this->add_action_buttons();
    }
}
